import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { AssistantTabs } from "@/components/admin/assistant/AssistantAdmin";
import { AssistantTexts } from "@/components/admin/assistant/AssistantTexts";
import { requirePermission } from "@/lib/admin/access";
import { languageNames } from "@/lib/admin/language-names";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAssistantOverview } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";

type Props = PageProps<"/[locale]/admin/assistant/texts">;

export async function generateMetadata({ params }: Props) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.assistant.tabs.texts);
}

/** The assistant's greeting and the shop's facts for it (settings.manage). */
async function Texts({ params }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  const texts = dict.admin.assistant;
  const user = await requirePermission(locale, "settings.manage", `/${locale}/admin/assistant/texts`);
  const overview = await getAssistantOverview();
  return (
    <AdminShell locale={locale} texts={dict.admin} current="assistant" permissions={user.permissions}>
      <AssistantTabs locale={locale} texts={texts} current="texts" canManage />
      <AdminCard title={texts.tabs.texts} id="assistant-texts">
        <p className="mb-3 text-sm text-muted">{texts.textsIntro}</p>
        {overview ? <AssistantTexts values={overview.texts} names={languageNames(overview.texts.map((t) => t.locale))} texts={texts} errors={dict.assistant.errors} /> : <FormAlert kind="error">{dict.assistant.errors.generic}</FormAlert>}
      </AdminCard>
    </AdminShell>
  );
}

export default function AssistantTextsPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Texts {...props} />
    </Suspense>
  );
}
