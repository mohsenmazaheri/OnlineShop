import { describe, expect, it } from "vitest";
import { defaultBranding } from "@/lib/store/settings";
import { siteJsonLd } from "./site";

const store = { name: "Shop", contact: { email: null, phone: null, address: null }, branding: defaultBranding };

describe("siteJsonLd", () => {
  it("describes the shop and how to search it in the language", () => {
    const data = siteJsonLd({ store, site: "https://shop.test", locale: "en" });
    const [shop, website] = data["@graph"] as Record<string, unknown>[];
    expect(shop).toEqual({ "@type": "OnlineStore", "@id": "https://shop.test/#store", name: "Shop", url: "https://shop.test/en" });
    expect(website).toMatchObject({ "@type": "WebSite", url: "https://shop.test/en", inLanguage: "en", publisher: { "@id": "https://shop.test/#store" } });
    expect(website.potentialAction).toEqual({
      "@type": "SearchAction",
      target: { "@type": "EntryPoint", urlTemplate: "https://shop.test/en/search?q={search_term_string}" },
      "query-input": "required name=search_term_string",
    });
  });

  it("adds the logo (absolute) and only the contact details the shop entered", () => {
    const data = siteJsonLd({
      store: { ...store, contact: { email: "hi@shop.test", phone: null, address: "Main St 1" }, branding: { ...defaultBranding, logoUrl: "/api/v1/media/k/300.webp" } },
      site: "https://shop.test",
      locale: "fa",
    });
    expect((data["@graph"] as Record<string, unknown>[])[0]).toMatchObject({ logo: "https://shop.test/api/v1/media/k/300.webp", email: "hi@shop.test", address: "Main St 1" });
    expect((data["@graph"] as Record<string, unknown>[])[0]).not.toHaveProperty("telephone");
  });
});
