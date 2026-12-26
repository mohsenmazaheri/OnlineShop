import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { AssistantConversation, AssistantTabs } from "@/components/admin/assistant/AssistantAdmin";
import { requirePermission } from "@/lib/admin/access";
import { adminHref } from "@/lib/admin/sections";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAssistantConversation } from "@/lib/account/session";
import { messageTime } from "@/lib/assistant/assistant";
import { loadDisplayCurrency } from "@/lib/currency/load";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { fillText } from "@/lib/i18n/fill";
import { loadStore } from "@/lib/store/load";

type Props = PageProps<"/[locale]/admin/assistant/conversations/[id]">;

export async function generateMetadata({ params }: Props) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.assistant.title);
}

/** One conversation with the assistant (customers.view). */
async function Conversation({ params }: Props) {
  const { locale: requested, id } = await params;
  const locale = routeLocale(requested);
  const dict = await getDictionary(locale);
  const texts = dict.admin.assistant;
  const user = await requirePermission(locale, "customers.view", `/${locale}/admin/assistant/conversations/${encodeURIComponent(id)}`);
  const [conversation, store] = await Promise.all([getAssistantConversation(id, locale), loadStore()]);
  if (!conversation) notFound();
  const { money } = await loadDisplayCurrency(locale, store.currency);
  return (
    <AdminShell locale={locale} texts={dict.admin} current="assistant" permissions={user.permissions}>
      <AssistantTabs locale={locale} texts={texts} current={null} canManage={user.permissions.includes("settings.manage")} />
      <AdminCard title={fillText(texts.conversation, { date: messageTime(conversation.startedUtc, locale, store.timeZone) }, locale)} id="assistant-conversation">
        <AssistantConversation conversation={conversation} locale={locale} timeZone={store.timeZone} texts={texts} chatTexts={dict.assistant} money={money} canSeeCustomer={user.permissions.includes("customers.view")} />
      </AdminCard>
      <p>
        <Link href={adminHref(locale, "/assistant")} className="text-sm text-primary underline">
          {texts.backToList}
        </Link>
      </p>
    </AdminShell>
  );
}

export default function AssistantConversationPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Conversation {...props} />
    </Suspense>
  );
}
