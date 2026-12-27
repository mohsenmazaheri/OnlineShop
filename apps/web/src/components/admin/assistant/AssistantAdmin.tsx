import Link from "next/link";
import { AnswerBody, AnswerProducts } from "@/components/assistant/AnswerBody";
import { Bubble, MessageBody } from "@/components/assistant/MessageParts";
import { Badge } from "@/components/ui/Surface";
import type { components } from "@/lib/api/schema";
import { adminHref } from "@/lib/admin/sections";
import { messageTime } from "@/lib/assistant/assistant";
import type { DisplayCurrency } from "@/lib/currency/display";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { nativeLanguageName } from "@/lib/i18n/display-names";
import { fillText } from "@/lib/i18n/fill";
import { formatNumber, formatPercent } from "@/lib/i18n/format-money";
import { Pager } from "../MessagesAdmin";

type Texts = Dictionary["admin"]["assistant"];
export type AssistantOverview = components["schemas"]["AssistantOverview"];
export type AssistantFilter = NonNullable<components["schemas"]["AssistantFilter"]>;

export const assistantFilters = ["All", "Unanswered", "NotHelpful"] as const satisfies readonly AssistantFilter[];

const pill =
  "rounded-full border border-border px-4 py-1.5 text-sm hover:border-primary aria-[current=page]:border-primary aria-[current=page]:bg-primary aria-[current=page]:text-primary-foreground";

/** The assistant's pages as tabs (plain links); the shop's texts belong to those who may change settings. */
export function AssistantTabs({ locale, texts, current, canManage }: { locale: string; texts: Texts; current: "questions" | "texts" | null; canManage: boolean }) {
  const tabs = [{ tab: "questions", path: "" }, ...(canManage ? [{ tab: "texts", path: "/texts" } as const] : [])] as const;
  return (
    <nav aria-label={texts.tabsLabel} className="flex flex-wrap gap-2">
      {tabs.map(({ tab, path }) => (
        <Link key={tab} href={adminHref(locale, `/assistant${path}`)} aria-current={tab === current ? "page" : undefined} className={pill}>
          {texts.tabs[tab]}
        </Link>
      ))}
    </nav>
  );
}

/** Whether customers get answers now, and if not, what to do about it. */
export function AssistantState({ overview, locale, texts }: { overview: AssistantOverview; locale: string; texts: Texts }) {
  if (!overview.available) return <p className="rounded-xl bg-surface-muted p-3 text-sm">{texts.off}</p>;
  const broken = overview.health === "Unreachable" || overview.health === "ModelMissing";
  return (
    <p role={broken ? "alert" : undefined} className={`rounded-xl p-3 text-sm ${broken ? "border border-danger" : "bg-surface-muted"}`}>
      {fillText(texts.health[overview.health], { model: overview.model }, locale)}
    </p>
  );
}

/** The last days in numbers (no customer in them). */
export function AssistantReport({ overview, locale, texts }: { overview: AssistantOverview; locale: string; texts: Texts }) {
  const number = (value: number) => formatNumber(value, locale);
  const rated = overview.helpful + overview.notHelpful;
  const tiles = [
    { label: texts.questions, value: number(overview.questions) },
    { label: texts.answered, value: number(overview.answers) },
    { label: texts.unanswered, value: number(overview.unanswered) },
    { label: texts.failed, value: number(overview.failed) },
    { label: texts.helpful, value: rated === 0 ? "—" : `${formatPercent(overview.helpful / rated, locale)} (${number(overview.helpful)}/${number(rated)})` },
    { label: texts.average, value: overview.averageSeconds === null ? "—" : fillText(texts.seconds, { count: overview.averageSeconds }, locale) },
    { label: texts.tokens, value: `${number(overview.inputTokens)} / ${number(overview.outputTokens)}` },
  ];
  return (
    <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
      {tiles.map((tile) => (
        <div key={tile.label} className="flex flex-col gap-1 rounded-xl bg-surface-muted p-3">
          <dt className="text-xs text-muted">{tile.label}</dt>
          <dd className="text-lg font-bold">{tile.value}</dd>
        </div>
      ))}
    </dl>
  );
}

type ListProps = { page: components["schemas"]["AssistantQuestionPage"]; filter: AssistantFilter; locale: string; timeZone: string | null; texts: Texts; pagerTexts: Dictionary["messages"]["admin"] };

/** What customers asked, newest first; each opens its conversation. */
export function AssistantQuestions({ page, filter, locale, timeZone, texts, pagerTexts }: ListProps) {
  const path = adminHref(locale, "/assistant");
  return (
    <div className="flex flex-col gap-3">
      <nav aria-label={texts.filter} className="flex flex-wrap gap-2">
        {assistantFilters.map((f) => (
          <Link key={f} href={f === "All" ? path : `${path}?status=${f}`} aria-current={f === filter ? "page" : undefined} className={pill}>
            {texts.filters[f]}
          </Link>
        ))}
      </nav>
      {page.items.length === 0 ? (
        <p className="text-sm text-muted">{texts.empty}</p>
      ) : (
        <ul className="flex flex-col divide-y divide-border">
          {page.items.map((q, i) => (
            <li key={`${q.conversationId}-${i}`}>
              <Link href={adminHref(locale, `/assistant/conversations/${q.conversationId}`)} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-3 text-sm hover:bg-surface-muted">
                <span dir="auto" className="min-w-0 flex-1 basis-60 break-words">
                  {q.question}
                </span>
                {!q.answered && <Badge>{texts.notAnswered}</Badge>}
                {q.helpful !== null && <Badge>{q.helpful ? texts.helped : texts.notHelped}</Badge>}
                <span className="w-full text-xs text-muted">{[messageTime(q.askedUtc, locale, timeZone), nativeLanguageName(q.locale)].join(" · ")}</span>
              </Link>
            </li>
          ))}
        </ul>
      )}
      <Pager texts={pagerTexts} locale={locale} path={path} filters={{ status: filter === "All" ? "" : filter, q: "" }} page={page.page} total={page.total} pageSize={page.pageSize} />
    </div>
  );
}

type ConversationProps = {
  conversation: components["schemas"]["AssistantConversationView"];
  locale: string;
  timeZone: string | null;
  texts: Texts;
  chatTexts: Dictionary["assistant"];
  money: DisplayCurrency;
  /** The reader may open the customer's page. */
  canSeeCustomer: boolean;
};

/** One conversation as the customer saw it. */
export function AssistantConversation({ conversation, locale, timeZone, texts, chatTexts, money, canSeeCustomer }: ConversationProps) {
  const { customerId } = conversation;
  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm text-muted">
        {customerId && canSeeCustomer ? (
          <Link href={adminHref(locale, `/customers/${customerId}`)} className="text-primary underline">
            {texts.customer}
          </Link>
        ) : customerId ? (
          texts.customer
        ) : (
          texts.guest
        )}
        {" · "}
        {nativeLanguageName(conversation.locale)}
      </p>
      <div className="flex flex-col gap-2">
        {conversation.messages.map((m) => (
          <Bubble
            key={m.number}
            own={!m.fromCustomer}
            who={m.fromCustomer ? texts.customer : chatTexts.assistant}
            meta={[messageTime(m.sentUtc, locale, timeZone), m.helpful === null ? null : m.helpful ? texts.helped : texts.notHelped].filter(Boolean).join(" · ")}
          >
            {m.fromCustomer ? <MessageBody body={m.body} /> : <AnswerBody text={m.body || chatTexts.unknown} />}
            <AnswerProducts products={m.products} locale={locale} money={money} texts={chatTexts} />
          </Bubble>
        ))}
      </div>
      <p className="text-xs text-muted">{texts.kept}</p>
    </div>
  );
}
