/** Helpers of the accounting report pages: which reports exist, their filters from the address, links and period labels. Pure. */

export const reportKinds = ["profit-loss", "balance-sheet", "ledger", "sales", "tax", "inventory"] as const;

export type ReportKind = (typeof reportKinds)[number];

export type ReportGrouping = "Month" | "Day";

/** The filters a report reads (empty: the API's default). */
export type ReportFilters = { from: string; to: string; asOf: string; accountId: string; groupBy: ReportGrouping | "" };

/** True for a report the pages know (guards the dynamic route segment). */
export function isReportKind(value: unknown): value is ReportKind {
  return typeof value === "string" && (reportKinds as readonly string[]).includes(value);
}

/** Which filters a report has: a period, a day, an account, rows by day or month. */
export function reportFields(kind: ReportKind): { period: boolean; asOf: boolean; account: boolean; grouping: boolean } {
  return {
    period: kind === "profit-loss" || kind === "ledger" || kind === "sales" || kind === "tax",
    asOf: kind === "balance-sheet",
    account: kind === "ledger",
    grouping: kind === "sales" || kind === "tax",
  };
}

const isoDate = (value: unknown) => (typeof value === "string" && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : "");
const isId = (value: unknown) => (typeof value === "string" && /^[0-9a-f-]{36}$/i.test(value) ? value : "");

/** The filters from a page's search parameters; anything malformed is dropped (the API then uses its default). */
export function readReportFilters(query: Record<string, string | string[] | undefined>): ReportFilters {
  const groupBy = query.groupBy === "Day" || query.groupBy === "Month" ? query.groupBy : "";
  return { from: isoDate(query.from), to: isoDate(query.to), asOf: isoDate(query.asOf), accountId: isId(query.accountId), groupBy };
}

/** The search part for a report's API call, page link or Excel file: only the filters the report has. */
export function reportSearch(kind: ReportKind, filters: ReportFilters, locale?: string): string {
  const fields = reportFields(kind);
  const params = new URLSearchParams();
  if (fields.account && filters.accountId) params.set("accountId", filters.accountId);
  if (fields.period && filters.from) params.set("from", filters.from);
  if (fields.period && filters.to) params.set("to", filters.to);
  if (fields.asOf && filters.asOf) params.set("asOf", filters.asOf);
  if (fields.grouping && filters.groupBy) params.set("groupBy", filters.groupBy);
  if (locale) params.set("locale", locale);
  return params.toString();
}

/** The Excel file of a report as shown (through the site's /api proxy, so the session cookie goes with it). */
export function exportHref(kind: ReportKind, filters: ReportFilters, locale: string): string {
  return `/api/v1/admin/accounting/reports/${kind}/xlsx?${reportSearch(kind, filters, locale)}`;
}

/** A row's period in the reader's calendar: a day, or a month and year (Persian months for fa). */
export function periodLabel(start: string, grouping: ReportGrouping, locale: string): string {
  const date = new Date(`${start}T12:00:00Z`);
  if (Number.isNaN(date.getTime())) return start;
  const options: Intl.DateTimeFormatOptions = grouping === "Day" ? { dateStyle: "medium", timeZone: "UTC" } : { year: "numeric", month: "long", timeZone: "UTC" };
  try {
    return new Intl.DateTimeFormat(locale, options).format(date);
  } catch {
    return start;
  }
}
