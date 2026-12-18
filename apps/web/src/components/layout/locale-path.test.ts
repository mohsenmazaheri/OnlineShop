import { describe, expect, it } from "vitest";
import { activeTab, alternatePaths, switchLocalePath } from "./locale-path";

const locales = ["fa", "en", "de"];

describe("switchLocalePath", () => {
  it("keeps the page and swaps the language", () => {
    expect(switchLocalePath("/fa/account/addresses", "en", locales)).toBe("/en/account/addresses");
    expect(switchLocalePath("/fa", "de", locales)).toBe("/de");
    expect(switchLocalePath("/fa/", "de", locales)).toBe("/de");
  });

  it("goes to the home page of that language when the path has no known locale", () => {
    expect(switchLocalePath("/xx/page", "en", locales)).toBe("/en");
    expect(switchLocalePath(null, "en", locales)).toBe("/en");
  });
});

describe("alternatePaths", () => {
  it("takes each language's own path from the page's hreflang links", () => {
    const links = [
      { hreflang: "en", href: "https://shop.example/en/p/1003/orvia-x1" },
      { hreflang: "fa", href: "https://shop.example/fa/p/1003/%DA%AF%D9%88%D8%B4%DB%8C" },
      { hreflang: "x-default", href: "https://shop.example/fa/p/1003/x" },
      { hreflang: "de", href: "https://shop.example/en/p/1003/orvia-x1" },
      { hreflang: "it", href: "https://shop.example/it/p/1003/orvia" },
      { hreflang: "fa", href: "http://[bad" },
    ];

    expect(alternatePaths(links, locales)).toEqual({ en: "/en/p/1003/orvia-x1", fa: "/fa/p/1003/%DA%AF%D9%88%D8%B4%DB%8C" });
  });
});

describe("activeTab", () => {
  it.each([
    ["/fa", "home"],
    ["/fa/", "home"],
    ["/fa/cart", "cart"],
    ["/fa/account", "account"],
    ["/fa/account/addresses", "account"],
    ["/fa/accounting", null],
    ["/fa/search", null],
    [null, null],
  ] as const)("%s → %s", (path, tab) => {
    expect(activeTab(path, "fa")).toBe(tab);
  });
});
