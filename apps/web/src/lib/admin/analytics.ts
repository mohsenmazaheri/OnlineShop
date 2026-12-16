import type { components } from "@/lib/api/schema";
import type { MarketingTags } from "@/lib/analytics/tags";
import { chartBars } from "./dashboard";

export type AnalyticsReport = components["schemas"]["AnalyticsReport"];
export type ChannelReport = components["schemas"]["ChannelReport"];
export type TrafficChannel = components["schemas"]["TrafficChannel"];
export type SearchTermsReport = components["schemas"]["SearchTermsReport"];
export type NotFoundRow = components["schemas"]["NotFoundRow"];

/** The analytics pages, as tabs under /admin/analytics. */
export const analyticsTabs = [
  { tab: "visits", path: "" },
  { tab: "channels", path: "/channels" },
  { tab: "search", path: "/search" },
  { tab: "notFound", path: "/not-found" },
] as const;

export type AnalyticsTab = (typeof analyticsTabs)[number]["tab"];

const isoDay = /^\d{4}-\d{2}-\d{2}$/;

/** The report's query from the page's ?from=&to= (shop days, yyyy-mm-dd); anything else is left to the default. */
export function analyticsQuery(from: unknown, to: unknown): string {
  const params = new URLSearchParams();
  if (typeof from === "string" && isoDay.test(from)) params.set("from", from);
  if (typeof to === "string" && isoDay.test(to)) params.set("to", to);
  const query = params.toString();
  return query ? `?${query}` : "";
}

/** Bars of the visits per day (the dashboard's geometry). */
export function visitBars(days: AnalyticsReport["days"], width: number, height: number) {
  return chartBars(
    days.map((d) => ({ date: d.day, sales: d.visits, orders: d.orders })),
    width,
    height,
  );
}

/** What a counted page is called in the report: the home page, a product's name, or its address. */
export function pageLabel(target: string, title: string | null | undefined, home: string): string {
  if (target === "/") return home;
  return title ?? `/${target}`;
}

/** The address of a counted page in the shop (the product number is enough: the shop redirects to its slug). */
export function pageHref(locale: string, target: string): string {
  return target === "/" ? `/${locale}` : `/${locale}/${target}`;
}

/** The tags form's request: texts as typed (the API trims, normalizes and checks them). */
export function tagsRequest(form: FormData): MarketingTags {
  const text = (name: string) => {
    const value = form.get(name);
    return typeof value === "string" && value.trim() ? value.trim() : null;
  };
  return { gtmId: text("gtmId"), ga4Id: text("ga4Id"), metaPixelId: text("metaPixelId"), matomoUrl: text("matomoUrl"), matomoSiteId: text("matomoSiteId") };
}

/** The channel report's query: the period, and touch=first for the first touch (last by default). */
export function channelQuery(from: unknown, to: unknown, touch: unknown): string {
  const base = analyticsQuery(from, to);
  if (touch !== "first") return base;
  return base ? `${base}&firstTouch=true` : "?firstTouch=true";
}

/** The search report's query: one of the shop's languages, or all. */
export function searchQuery(locale: unknown, locales: readonly string[]): string {
  return typeof locale === "string" && locales.includes(locale) ? `?locale=${locale}` : "";
}

/** The SEO page with the redirect form filled in for an address of the 404 report. */
export function redirectHref(locale: string, path: string): string {
  return `/${locale}/admin/seo?from=${encodeURIComponent(path)}#redirects`;
}

/** A channel's share of the paid sales (0–1), for the bar beside it. */
export function share(part: number, total: number): number {
  return total > 0 ? Math.min(1, Math.max(0, part / total)) : 0;
}
