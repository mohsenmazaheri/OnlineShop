import { adminSections } from "@/lib/admin/sections";

/** The WCAG 2.2 level A and AA rules axe checks (and nothing beyond AA, such as best practices or AAA). */
export const wcagTags = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22a", "wcag22aa"] as const;

export type Theme = "light" | "dark";

/** How a page is looked at: a theme and a screen (phones get the bottom tab bar and the compact header). */
export type View = { label: string; theme: Theme; width: number; height: number; mobile: boolean };
/** The views every audited page is checked in: desktop light and dark, and a phone. */
export const views: readonly View[] = [
  { label: "light", theme: "light", width: 1280, height: 900, mobile: false },
  { label: "dark", theme: "dark", width: 1280, height: 900, mobile: false },
  { label: "phone, light", theme: "light", width: 390, height: 844, mobile: true },
];

/** Addresses of real catalogue and content items to visit (path after the locale, e.g. "c/phones"); null when none. */
export type FoundPages = {
  category: string | null;
  product: string | null;
  brand: string | null;
  landing: string | null;
  post: string | null;
  page: string | null;
};

/**
 * The storefront pages one locale is audited on: every kind of public page (only those the shop has), the account and
 * checkout forms a visitor sees signed out, and the "not found" page.
 */
export function storefrontPaths(locale: string, found: FoundPages): string[] {
  const items = [found.category, found.product, found.brand, found.landing, found.post, found.page].filter((p): p is string => !!p);
  return [
    "",
    ...items,
    "search?q=a",
    "blog",
    "contact",
    "cart",
    "compare",
    "account/login",
    "account/register",
    "account/forgot-password",
    "no-such-page-for-the-audit",
  ].map((path) => (path ? `/${locale}/${path}` : `/${locale}`));
}

/** The pages a signed-in customer sees (the admin is one too), with one of their orders when there is one. */
export function accountPaths(locale: string, orderNumber: number | null): string[] {
  return ["account", "account/orders", "account/wishlist", "account/addresses", "account/privacy", "checkout"]
    .map((path) => `/${locale}/${path}`)
    .concat(orderNumber ? [`/${locale}/admin/orders/${orderNumber}`] : []);
}

/** The admin panel's pages: its start page, every section of the menu, and one product's editor when there is one. */
export function adminPaths(locale: string, productNumber: number | null): string[] {
  return [
    `/${locale}/admin`,
    ...adminSections.map((s) => `/${locale}/admin${s.path}`),
    ...(productNumber ? [`/${locale}/admin/products/${productNumber}`] : []),
  ];
}

/** What axe reports for one rule on one page (its result type, trimmed to what the report needs). */
export type Violation = { id: string; impact?: string | null; help: string; helpUrl: string; nodes: { target: unknown[]; failureSummary?: string }[] };
export type PageResult = { url: string; view: string; violations: Violation[] };

/** Every failing element, one line each (A11Y_DETAILS=1): page, view, rule, element and what axe found. */
export function details(results: readonly PageResult[]): string[] {
  return results.flatMap((r) =>
    r.violations.flatMap((v) =>
      v.nodes.map((n) => `${r.url} (${r.view}) ${v.id} ${JSON.stringify(n.target)}: ${(n.failureSummary ?? "").replace(/\s+/g, " ").trim()}`),
    ),
  );
}

/** One line per rule: how many elements on how many pages, with one example; the most serious rules first. */
export function summarize(results: readonly PageResult[]): string[] {
  const rank: Record<string, number> = { critical: 0, serious: 1, moderate: 2, minor: 3 };
  const rules = new Map<string, { violation: Violation; elements: number; pages: Set<string>; example: string }>();
  for (const result of results)
    for (const violation of result.violations) {
      const entry = rules.get(violation.id) ?? { violation, elements: 0, pages: new Set<string>(), example: "" };
      entry.elements += violation.nodes.length;
      entry.pages.add(`${result.url} (${result.view})`);
      if (!entry.example) entry.example = `${result.url} (${result.view}): ${JSON.stringify(violation.nodes[0]?.target ?? [])}`;
      rules.set(violation.id, entry);
    }
  return [...rules.values()]
    .sort((a, b) => (rank[a.violation.impact ?? ""] ?? 4) - (rank[b.violation.impact ?? ""] ?? 4) || b.elements - a.elements)
    .map(
      ({ violation, elements, pages, example }) =>
        `${violation.impact ?? "?"} ${violation.id}: ${violation.help} — ${elements} elements on ${pages.size} pages, e.g. ${example} (${violation.helpUrl})`,
    );
}
