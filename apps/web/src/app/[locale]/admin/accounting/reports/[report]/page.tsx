import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { BalanceSheetView, InventoryView, LedgerView, ProfitLossView, SalesView, TaxView } from "@/components/admin/accounting/ReportViews";
import { PrintButton } from "@/components/orders/PrintButton";
import { buttonClass } from "@/components/ui/Button";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getLedgerAccounts, getReport, type ReportData } from "@/lib/account/session";
import { exportHref, isReportKind, readReportFilters, reportFields, reportSearch, type ReportKind } from "@/lib/accounting/reports";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/reports/[report]">) {
  const { locale, report } = await params;
  const dict = await getDictionary(routeLocale(locale));
  return accountMetadata(isReportKind(report) ? dict.admin.reportNames[report] : dict.admin.reportsTitle);
}

type Props = PageProps<"/[locale]/admin/accounting/reports/[report]">;

const day = (date: string, locale: string) => formatDate(`${date}T12:00:00Z`, locale);

/** The report's period (or day) as the API answered it, for the heading and the printout. */
function subtitle(kind: ReportKind, data: ReportData[ReportKind], texts: Dictionary["admin"], locale: string): string {
  if ("asOf" in data) return texts.reportOn.replace("{date}", day(data.asOf, locale));
  if ("from" in data && "to" in data) return texts.reportPeriodRange.replace("{from}", day(data.from, locale)).replace("{to}", day(data.to, locale));
  return kind === "inventory" ? texts.reportNow : "";
}

function ReportBody({ kind, data, locale, texts }: { kind: ReportKind; data: ReportData[ReportKind]; locale: string; texts: Dictionary["admin"] }) {
  switch (kind) {
    case "profit-loss":
      return <ProfitLossView locale={locale} texts={texts} report={data as ReportData["profit-loss"]} />;
    case "balance-sheet":
      return <BalanceSheetView locale={locale} texts={texts} report={data as ReportData["balance-sheet"]} />;
    case "ledger":
      return <LedgerView locale={locale} texts={texts} report={data as ReportData["ledger"]} />;
    case "sales":
      return <SalesView locale={locale} texts={texts} report={data as ReportData["sales"]} />;
    case "tax":
      return <TaxView locale={locale} texts={texts} report={data as ReportData["tax"]} />;
    default:
      return <InventoryView locale={locale} texts={texts} report={data as ReportData["inventory"]} />;
  }
}

/** One report (accounting.view): a GET form for its filters, the report, its Excel file and the print dialog. */
async function Report({ params, searchParams }: Props) {
  const { locale: raw, report } = await params;
  const locale = routeLocale(raw);
  const texts = (await getDictionary(locale)).admin;
  const user = await requirePermission(locale, "accounting.view", `/${locale}/admin/accounting/reports/${report}`);
  if (!isReportKind(report)) notFound();
  const kind = report;
  const filters = readReportFilters(await searchParams);
  const fields = reportFields(kind);
  const backwards = fields.period && filters.from !== "" && filters.to !== "" && filters.from > filters.to;
  const needsAccount = fields.account && !filters.accountId;
  const [data, accounts] = await Promise.all([
    backwards || needsAccount ? null : getReport(kind, reportSearch(kind, filters, locale)),
    fields.account ? getLedgerAccounts() : null,
  ]);
  const field = "h-11 rounded-xl border border-border bg-surface px-3";
  const from = filters.from || (data && "from" in data ? data.from : "");
  const to = filters.to || (data && "to" in data ? data.to : "");

  return (
    <AdminShell locale={locale} texts={texts} current="reports" permissions={user.permissions}>
      <Link href={`/${locale}/admin/accounting/reports`} className="text-sm text-primary hover:underline print:hidden">
        {texts.backToReports}
      </Link>
      <form method="get" className="flex flex-wrap items-end gap-2 print:hidden">
        {fields.account && (
          <label className="flex min-w-60 flex-col gap-1 text-sm">
            <span className="font-medium">{texts.entryAccount}</span>
            <select name="accountId" defaultValue={filters.accountId} required className={field}>
              <option value="">{texts.reportChooseAccount}</option>
              {(accounts ?? []).map((a) => (
                <option key={a.id} value={a.id}>
                  {" ".repeat(a.depth * 2)}
                  {a.code} · {a.name}
                </option>
              ))}
            </select>
          </label>
        )}
        {fields.period && (
          <>
            <label className="flex flex-col gap-1 text-sm">
              <span className="font-medium">{texts.journalFrom}</span>
              <input type="date" name="from" defaultValue={from} dir="ltr" className={field} />
            </label>
            <label className="flex flex-col gap-1 text-sm">
              <span className="font-medium">{texts.journalTo}</span>
              <input type="date" name="to" defaultValue={to} dir="ltr" className={field} />
            </label>
          </>
        )}
        {fields.asOf && (
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.trialAsOf}</span>
            <input type="date" name="asOf" defaultValue={filters.asOf || (data && "asOf" in data ? data.asOf : "")} dir="ltr" className={field} />
          </label>
        )}
        {fields.grouping && (
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.reportGroupBy}</span>
            <select name="groupBy" defaultValue={filters.groupBy || "Month"} className={field}>
              <option value="Month">{texts.reportByMonth}</option>
              <option value="Day">{texts.reportByDay}</option>
            </select>
          </label>
        )}
        {(fields.period || fields.asOf || fields.account) && (
          <button type="submit" className="h-11 rounded-xl border border-border px-4 text-sm font-medium hover:bg-surface-muted">
            {texts.journalFilter}
          </button>
        )}
      </form>
      {backwards && <FormAlert kind="error">{texts.accountingErrors.period_invalid}</FormAlert>}
      {needsAccount && <p className="text-sm text-muted">{texts.reportChooseAccount}</p>}
      {!backwards && !needsAccount && !data && <FormAlert kind="error">{texts.reportFailed}</FormAlert>}
      {data && (
        <AdminCard title={texts.reportNames[kind]} id="report">
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
            <p className="text-sm text-muted">{subtitle(kind, data, texts, locale)}</p>
            <div className="flex flex-wrap gap-2 print:hidden">
              <a href={exportHref(kind, filters, locale)} download className={buttonClass("secondary", "md")}>
                {texts.reportExcel}
              </a>
              <PrintButton label={texts.reportPrint} />
            </div>
          </div>
          <ReportBody kind={kind} data={data} locale={locale} texts={texts} />
        </AdminCard>
      )}
    </AdminShell>
  );
}

/** The report's name (and locale) are read inside Suspense: the page is rendered per request. */
export default function ReportPage(props: Props) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Report {...props} />
    </Suspense>
  );
}
