import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminShell } from "@/components/admin/AdminShell";
import { AnalyticsTabs } from "@/components/admin/AnalyticsTabs";
import { Panel } from "@/components/admin/MarketingReports";
import { NotFoundList } from "@/components/admin/NotFoundList";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getNotFound } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

type Props = PageProps<"/[locale]/admin/analytics/not-found">;

export async function generateMetadata({ params }: Props) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.notFoundTitle);
}

/** The addresses that answered "not found" (reports.view); fixing them needs catalog.manage. */
async function NotFoundReport({ locale, texts }: { locale: Locale; texts: Dictionary["admin"] }) {
  const user = await requirePermission(locale, "reports.view", `/${locale}/admin/analytics/not-found`);
  const rows = await getNotFound();

  return (
    <AdminShell locale={locale} texts={texts} current="analytics" permissions={user.permissions}>
      <AnalyticsTabs locale={locale} texts={texts} current="notFound" />
      <p className="text-sm text-muted">{texts.notFoundIntro}</p>
      {rows ? (
        <Panel title={texts.notFoundTitle}>
          <NotFoundList locale={locale} texts={texts} rows={rows} canManage={user.permissions.includes("catalog.manage")} />
        </Panel>
      ) : (
        <FormAlert kind="error">{texts.analyticsFailed}</FormAlert>
      )}
    </AdminShell>
  );
}

export default async function NotFoundPage({ params }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <NotFoundReport locale={locale} texts={dict.admin} />
    </Suspense>
  );
}
