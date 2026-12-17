import { describe, expect, it } from "vitest";
import { adminSections } from "@/lib/admin/sections";
import { accountPaths, adminPaths, details, storefrontPaths, summarize, views, wcagTags, type PageResult } from "./audit";

describe("storefrontPaths", () => {
  it("lists every kind of public page the shop has, the signed-out forms and a missing page", () => {
    const paths = storefrontPaths("fa", { category: "c/phones", product: "p/1001/x", brand: null, landing: "l/offers", post: "blog/news", page: null });
    expect(paths[0]).toBe("/fa");
    expect(paths).toContain("/fa/c/phones");
    expect(paths).toContain("/fa/p/1001/x");
    expect(paths).toContain("/fa/l/offers");
    expect(paths).toContain("/fa/account/login");
    expect(paths).toContain("/fa/no-such-page-for-the-audit");
    expect(paths.some((p) => p.includes("null"))).toBe(false);
  });
});

describe("accountPaths", () => {
  it("visits the signed-in pages and an order's detail page", () => {
    expect(accountPaths("fa", 1004)).toEqual([
      "/fa/account",
      "/fa/account/orders",
      "/fa/account/wishlist",
      "/fa/account/addresses",
      "/fa/account/privacy",
      "/fa/checkout",
      "/fa/admin/orders/1004",
    ]);
    expect(accountPaths("fa", null)).toHaveLength(6);
  });
});

describe("adminPaths", () => {
  it("visits the start page, every menu section and a product editor", () => {
    const paths = adminPaths("en", 1001);
    expect(paths).toHaveLength(adminSections.length + 2);
    expect(paths).toContain("/en/admin");
    expect(paths).toContain("/en/admin/accounting/trial-balance");
    expect(paths.at(-1)).toBe("/en/admin/products/1001");
    expect(adminPaths("en", null)).toHaveLength(adminSections.length + 1);
  });
});

describe("summarize", () => {
  it("groups by rule, most serious first, with counts and an example", () => {
    const rule = (id: string, impact: string, nodes: number) => ({
      id,
      impact,
      help: `${id} help`,
      helpUrl: `https://dequeuniversity.com/rules/axe/${id}`,
      nodes: Array.from({ length: nodes }, (_, i) => ({ target: [`#e${i}`] })),
    });
    const results: PageResult[] = [
      { url: "/fa", view: "light", violations: [rule("region", "moderate", 3), rule("color-contrast", "serious", 1)] },
      { url: "/fa", view: "dark", violations: [rule("color-contrast", "serious", 2)] },
    ];
    expect(summarize(results)).toEqual([
      'serious color-contrast: color-contrast help — 3 elements on 2 pages, e.g. /fa (light): ["#e0"] (https://dequeuniversity.com/rules/axe/color-contrast)',
      'moderate region: region help — 3 elements on 1 pages, e.g. /fa (light): ["#e0"] (https://dequeuniversity.com/rules/axe/region)',
    ]);
    expect(summarize([])).toEqual([]);
  });

  it("lists every failing element in detail", () => {
    const results: PageResult[] = [
      { url: "/fa", view: "dark", violations: [{ id: "color-contrast", impact: "serious", help: "", helpUrl: "", nodes: [{ target: [".tint-1"], failureSummary: "Fix any of the following:\n  contrast 3.9" }] }] },
    ];
    expect(details(results)).toEqual(['/fa (dark) color-contrast [".tint-1"]: Fix any of the following: contrast 3.9']);
  });

  it("looks at both themes and at a phone screen", () => {
    expect(views.map((v) => v.theme)).toEqual(["light", "dark", "light"]);
    expect(views.filter((v) => v.mobile).every((v) => v.width < 768)).toBe(true);
    expect(new Set(views.map((v) => v.label)).size).toBe(views.length);
  });

  it("checks WCAG 2.2 A and AA only", () => {
    expect(wcagTags).toContain("wcag22aa");
    expect(wcagTags.some((t) => t.includes("aaa"))).toBe(false);
  });
});
