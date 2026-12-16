import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminShell } from "@/components/admin/AdminShell";
import { AnalyticsTabs, PeriodForm, periodSelect } from "@/components/admin/AnalyticsTabs";
import { ChannelReportView } from "@/components/admin/MarketingReports";
import { requirePermission } from "@/lib/admin/access";
import { channelQuery } from "@/lib/admin/analytics";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getChannelReport } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

type Props = PageProps<"/[locale]/admin/analytics/channels">;

export async function generateMetadata({ params }: Props) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.channelsTitle);
}

/** Sales by channel and campaign (reports.view): the period and the touch (last or first) are a GET form. */
async function Channels({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: Props["searchParams"] }) {
  const user = await requirePermission(locale, "reports.view", `/${locale}/admin/analytics/channels`);
  const query = await searchParams;
  const report = await getChannelReport(channelQuery(query.from, query.to, query.touch));

  return (
    <AdminShell locale={locale} texts={texts} current="analytics" permissions={user.permissions}>
      <AnalyticsTabs locale={locale} texts={texts} current="channels" />
      <p className="text-sm text-muted">{texts.channelsIntro}</p>
      <PeriodForm texts={texts} from={report?.from} to={report?.to}>
        <label className="flex flex-col gap-1 text-sm">
          <span>{texts.channelsTouch}</span>
          <select name="touch" defaultValue={report?.firstTouch ? "first" : "last"} className={periodSelect}>
            <option value="last">{texts.channelsLast}</option>
            <option value="first">{texts.channelsFirst}</option>
          </select>
        </label>
      </PeriodForm>
      {report ? <ChannelReportView locale={locale} texts={texts} report={report} /> : <FormAlert kind="error">{texts.analyticsFailed}</FormAlert>}
    </AdminShell>
  );
}

export default async function ChannelsPage({ params, searchParams }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Channels locale={locale} texts={dict.admin} searchParams={searchParams} />
    </Suspense>
  );
}
