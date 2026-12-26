import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { AssistantQuestions, AssistantReport, AssistantState, AssistantTabs, assistantFilters } from "@/components/admin/assistant/AssistantAdmin";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAssistantOverview, getAssistantQuestions } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { fillText } from "@/lib/i18n/fill";
import { readListFilters } from "@/lib/messages/messages";
import { loadStore } from "@/lib/store/load";

type Props = PageProps<"/[locale]/admin/assistant">;

export async function generateMetadata({ params }: Props) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.assistant.title);
}

/** The AI assistant: whether it answers, its last 30 days and what customers asked (customers.view). */
async function Assistant({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  const texts = dict.admin.assistant;
  const user = await requirePermission(locale, "customers.view", `/${locale}/admin/assistant`);
  const { filters, page } = readListFilters(await searchParams, assistantFilters);
  const filter = filters.status || "All";
  const [overview, questions, { timeZone }] = await Promise.all([getAssistantOverview(), getAssistantQuestions(filter, page), loadStore()]);
  return (
    <AdminShell locale={locale} texts={dict.admin} current="assistant" permissions={user.permissions}>
      <AssistantTabs locale={locale} texts={texts} current="questions" canManage={user.permissions.includes("settings.manage")} />
      <p className="text-sm text-muted">{texts.intro}</p>
      {overview && <AssistantState overview={overview} locale={locale} texts={texts} />}
      {overview && (
        <AdminCard title={fillText(texts.report, { days: overview.days }, locale)} id="assistant-report">
          <AssistantReport overview={overview} locale={locale} texts={texts} />
        </AdminCard>
      )}
      <AdminCard title={texts.questions} id="assistant-questions">
        <p className="mb-3 text-sm text-muted">{texts.hint}</p>
        {questions ? (
          <AssistantQuestions page={questions} filter={filter} locale={locale} timeZone={timeZone} texts={texts} pagerTexts={dict.messages.admin} />
        ) : (
          <FormAlert kind="error">{dict.assistant.errors.generic}</FormAlert>
        )}
      </AdminCard>
    </AdminShell>
  );
}

export default function AssistantPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Assistant {...props} />
    </Suspense>
  );
}
