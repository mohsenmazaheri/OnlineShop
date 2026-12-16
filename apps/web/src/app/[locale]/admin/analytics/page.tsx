import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminShell } from "@/components/admin/AdminShell";
import { AnalyticsReportView } from "@/components/admin/AnalyticsReport";
import { Button } from "@/components/ui/Button";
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

const input = "h-11 rounded-xl border border-border bg-surface px-3 text-sm";

/** The shop's own visit and sales statistics (permission reports.view); the period is a GET form (works without JS). */
async function Analytics({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: PageProps<"/[locale]/admin/analytics">["searchParams"] }) {
  const user = await requirePermission(locale, "reports.view", `/${locale}/admin/analytics`);
  const query = await searchParams;
  const report = await getAnalytics(analyticsQuery(query.from, query.to));

  return (
    <AdminShell locale={locale} texts={texts} current="analytics" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.analyticsIntro}</p>
      <form method="get" className="flex flex-wrap items-end gap-3">
        <label className="flex flex-col gap-1 text-sm">
          <span>{texts.analyticsFrom}</span>
          <input type="date" name="from" defaultValue={report?.from ?? ""} dir="ltr" className={input} />
        </label>
        <label className="flex flex-col gap-1 text-sm">
          <span>{texts.analyticsTo}</span>
          <input type="date" name="to" defaultValue={report?.to ?? ""} dir="ltr" className={input} />
        </label>
        <Button type="submit" variant="secondary">
          {texts.analyticsShow}
        </Button>
      </form>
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
