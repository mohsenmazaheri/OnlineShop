import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminShell } from "@/components/admin/AdminShell";
import { AnalyticsReportView } from "@/components/admin/AnalyticsReport";
import { AnalyticsTabs, PeriodForm } from "@/components/admin/AnalyticsTabs";
import { requirePermission } from "@/lib/admin/access";
import { analyticsQuery } from "@/lib/admin/analytics";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAnalytics } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/analytics">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.analyticsTitle);
}

/** The shop's own visit and sales statistics (permission reports.view); the period is a GET form (works without JS). */
async function Analytics({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: PageProps<"/[locale]/admin/analytics">["searchParams"] }) {
  const user = await requirePermission(locale, "reports.view", `/${locale}/admin/analytics`);
  const query = await searchParams;
  const report = await getAnalytics(analyticsQuery(query.from, query.to));

  return (
    <AdminShell locale={locale} texts={texts} current="analytics" permissions={user.permissions}>
      <AnalyticsTabs locale={locale} texts={texts} current="visits" />
      <p className="text-sm text-muted">{texts.analyticsIntro}</p>
      <PeriodForm texts={texts} from={report?.from} to={report?.to} />
      {report ? <AnalyticsReportView locale={locale} texts={texts} report={report} /> : <FormAlert kind="error">{texts.analyticsFailed}</FormAlert>}
    </AdminShell>
  );
}

export default async function AnalyticsPage({ params, searchParams }: PageProps<"/[locale]/admin/analytics">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Analytics locale={locale} texts={dict.admin} searchParams={searchParams} />
    </Suspense>
  );
}
