import Link from "next/link";
import { format } from "@/lib/account/digits";
import type { ContactDetail, ContactPage, SubscriberPage } from "@/lib/account/session";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatNumber } from "@/lib/i18n/format-money";
import { listSearch, type ListFilters } from "@/lib/messages/messages";
import { formatOrderNumber } from "@/lib/orders/format";
import { ContactReplyForm, ContactStatusButton, SubscriberDeleteButton } from "./MessageActions";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["messages"];

const statusTint: Record<string, string> = {
  New: "tint tint-1",
  Answered: "tint tint-0",
  Closed: "bg-surface-muted text-muted",
  Pending: "tint tint-1",
  Confirmed: "tint tint-0",
  Unsubscribed: "bg-surface-muted text-muted",
};

function Badge({ status, label }: { status: string; label: string }) {
  return <span className={`${statusTint[status] ?? "bg-surface-muted text-muted"} rounded-full px-2.5 py-0.5 text-xs font-bold whitespace-nowrap`}>{label}</span>;
}

/** Status and search as a GET form (works without JavaScript). */
export function ListFilterForm({ statuses, labels, filters, all, search, show }: {
  statuses: readonly string[];
  labels: Record<string, string>;
  filters: ListFilters<string>;
  all: string;
  search: string;
  show: string;
}) {
  return (
    <form method="get" className="flex flex-wrap items-end gap-2">
      <select name="status" defaultValue={filters.status} aria-label={show} className="h-11 rounded-xl border border-border bg-surface px-3 text-sm">
        <option value="">{all}</option>
        {statuses.map((s) => (
          <option key={s} value={s}>
            {labels[s] ?? s}
          </option>
        ))}
      </select>
      <input name="q" defaultValue={filters.q} placeholder={search} aria-label={search} className="h-11 min-w-48 flex-1 rounded-xl border border-border bg-surface px-3 text-sm" />
      <button type="submit" className="h-11 rounded-xl border border-border px-4 text-sm font-semibold hover:bg-surface-muted">
        {show}
      </button>
    </form>
  );
}

/** Newer/older links of a paged list (texts: messages.admin). */
export function Pager({ texts, locale, path, filters, page, total, pageSize }: { texts: Texts["admin"]; locale: string; path: string; filters: ListFilters<string>; page: number; total: number; pageSize: number }) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  if (pages <= 1) return null;
  const href = (p: number) => {
    const search = listSearch(filters, p);
    return `${path}${search ? `?${search}` : ""}`;
  };
  return (
    <nav className="flex items-center justify-between gap-2 text-sm" aria-label={format(texts.pages, { page: formatNumber(page, locale), pages: formatNumber(pages, locale) })}>
      {page > 1 ? <Link href={href(page - 1)} className="text-primary hover:underline">{texts.newer}</Link> : <span />}
      <span className="text-muted">{format(texts.pages, { page: formatNumber(page, locale), pages: formatNumber(pages, locale) })}</span>
      {page < pages ? <Link href={href(page + 1)} className="text-primary hover:underline">{texts.older}</Link> : <span />}
    </nav>
  );
}

/** The contact inbox: newest first, unanswered ones marked. */
export function ContactInbox({ locale, texts, page, filters }: { locale: string; texts: Texts; page: ContactPage; filters: ListFilters<string> }) {
  const t = texts.admin;
  if (page.items.length === 0) return <p className="text-sm text-muted">{t.inboxEmpty}</p>;
  return (
    <div className="flex flex-col gap-3">
      <ul className="flex flex-col divide-y divide-border">
        {page.items.map((m) => (
          <li key={m.id}>
            <Link href={`/${locale}/admin/messages/${m.id}`} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-3 hover:bg-surface-muted">
              <span className="text-xs text-muted">#{formatOrderNumber(m.number, locale)}</span>
              <span className={`min-w-0 flex-1 truncate ${m.status === "New" ? "font-bold" : ""}`}>{m.subject}</span>
              <Badge status={m.status} label={t.statuses[m.status]} />
              <span className="w-full text-xs text-muted sm:w-auto">
                {m.name} · <bdi dir="ltr">{m.email}</bdi> · {formatDate(m.createdUtc, locale, true)}
                {m.replies > 0 && ` · ${t.inboxReplies}: ${formatNumber(m.replies, locale)}`}
              </span>
            </Link>
          </li>
        ))}
      </ul>
      <Pager texts={t} locale={locale} path={`/${locale}/admin/messages`} filters={filters} page={page.page} total={page.total} pageSize={page.pageSize} />
    </div>
  );
}

/** One message: the question, the answers sent and (for customers.manage) the reply form and status buttons. */
export function ContactMessageView({ locale, texts, message, canManage }: { locale: string; texts: Texts; message: ContactDetail; canManage: boolean }) {
  const t = texts.admin;
  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center gap-3">
        <h2 className="text-lg font-extrabold">{message.subject}</h2>
        <Badge status={message.status} label={t.statuses[message.status]} />
      </div>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt className="text-muted">{t.inboxFrom}</dt>
        <dd>
          {message.name} · <bdi dir="ltr">{message.email}</bdi>
          {message.phoneNumber && (
            <>
              {" · "}
              <bdi dir="ltr">{message.phoneNumber}</bdi>
            </>
          )}
          {message.fromCustomer && <span className="ms-2 rounded bg-surface-muted px-1.5 text-xs">{t.inboxCustomer}</span>}
        </dd>
        <dt className="text-muted">{t.inboxReceived}</dt>
        <dd>
          {formatDate(message.createdUtc, locale, true)} · #{formatOrderNumber(message.number, locale)}
        </dd>
      </dl>
      <section aria-labelledby="contact-question" className="rounded-2xl border border-border bg-surface p-4">
        <h3 id="contact-question" className="mb-2 text-sm font-bold">{t.inboxQuestion}</h3>
        <p dir="auto" className="text-sm whitespace-pre-line">{message.body}</p>
      </section>
      {message.replies.length > 0 && (
        <section aria-labelledby="contact-answers" className="flex flex-col gap-2">
          <h3 id="contact-answers" className="text-sm font-bold">{t.inboxAnswers}</h3>
          {message.replies.map((r, index) => (
            <div key={index} className="rounded-2xl bg-primary/10 p-3 text-sm">
              <p className="mb-1 text-xs text-muted">
                {r.staffName ?? t.inboxStaff} · {formatDate(r.sentUtc, locale, true)}
              </p>
              <p dir="auto" className="whitespace-pre-line">{r.body}</p>
            </div>
          ))}
        </section>
      )}
      {canManage && (
        <>
          <ContactReplyForm id={message.id} label={format(t.inboxReplyLabel, { email: message.email })} send={t.inboxReplySend} errors={texts.errors} />
          <div className="flex flex-wrap gap-2">
            {message.status !== "Closed" && <ContactStatusButton id={message.id} status="Closed" label={t.inboxClose} errors={texts.errors} />}
            {message.status !== "New" && <ContactStatusButton id={message.id} status="New" label={t.inboxReopen} errors={texts.errors} />}
          </div>
        </>
      )}
    </div>
  );
}

/** Newsletter addresses with their status; delete only for customers.manage. */
export function SubscriberList({ locale, texts, page, filters, canManage, languageNames }: {
  locale: string;
  texts: Texts;
  page: SubscriberPage;
  filters: ListFilters<string>;
  canManage: boolean;
  languageNames: Record<string, string>;
}) {
  const t = texts.admin;
  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm">
        {format(t.newsletterCounts, {
          confirmed: formatNumber(page.counts.confirmed, locale),
          pending: formatNumber(page.counts.pending, locale),
          unsubscribed: formatNumber(page.counts.unsubscribed, locale),
        })}
      </p>
      {page.items.length === 0 ? (
        <p className="text-sm text-muted">{t.newsletterEmpty}</p>
      ) : (
        <TableScroll label={t.newsletterTitle}>
          <table className="w-full text-sm">
            <thead className="text-start text-xs text-muted">
              <tr>
                <th className="py-2 pe-4 text-start font-medium">{texts.contactEmail}</th>
                <th className="py-2 pe-4 text-start font-medium">{t.newsletterLanguage}</th>
                <th className="py-2 pe-4 text-start font-medium">{t.newsletterSource}</th>
                <th className="py-2 pe-4 text-start font-medium">{t.newsletterSince}</th>
                <th className="py-2 pe-4 text-start font-medium">{t.newsletterStatus}</th>
                {canManage && <th className="py-2" />}
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {page.items.map((s) => (
                <tr key={s.id}>
                  <td className="py-2 pe-4">
                    <bdi dir="ltr">{s.email}</bdi>
                  </td>
                  <td className="py-2 pe-4">{languageNames[s.locale] ?? s.locale}</td>
                  <td className="py-2 pe-4">{s.source}</td>
                  <td className="py-2 whitespace-nowrap">{formatDate(s.confirmedUtc ?? s.createdUtc, locale)}</td>
                  <td className="py-2 pe-4">{s.status && <Badge status={s.status} label={t.newsletterStatuses[s.status]} />}</td>
                  {canManage && (
                    <td className="py-2 text-end">
                      <SubscriberDeleteButton id={s.id} label={t.newsletterDelete} confirmText={t.newsletterConfirmDelete} errors={texts.errors} />
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </TableScroll>
      )}
      <Pager texts={t} locale={locale} path={`/${locale}/admin/newsletter`} filters={filters} page={page.page} total={page.total} pageSize={page.pageSize} />
    </div>
  );
}
