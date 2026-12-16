// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { checkFeed, checkJsonLd, checkPage, checkSitemap, readPage, readSitemap, things } from "./checks";

const origin = "https://shop.test";

function page({ head = "", body = "<h1>Lamp</h1>", lang = "fa", dir = "rtl" } = {}) {
  return `<!DOCTYPE html><html lang="${lang}" dir="${dir}"><head><title>Lamp | Shop</title>
    <meta name="description" content="A good lamp.">
    <meta property="og:title" content="Lamp">
    <link rel="canonical" href="${origin}/fa/p/1/lamp">
    <link rel="alternate" hreflang="fa" href="${origin}/fa/p/1/lamp">
    <link rel="alternate" hreflang="en" href="${origin}/en/p/1/lamp">
    <link rel="alternate" hreflang="x-default" href="${origin}/fa/p/1/lamp">${head}</head><body>${body}
    <svg><title>icon</title></svg></body></html>`;
}

const expectation = { url: `${origin}/fa/p/1/lamp`, locale: "fa", indexable: true };

describe("readPage and checkPage", () => {
  it("passes a complete indexable page (icon titles inside svg do not count)", () => {
    const facts = readPage(page({ body: '<h1>Lamp</h1><script type="application/ld+json">{"@context":"https://schema.org"}</script>' }));
    expect(facts.titles).toEqual(["Lamp | Shop"]);
    expect(facts.jsonLd).toHaveLength(1);
    expect(checkPage(facts, expectation)).toEqual([]);
  });

  it("finds wrong language, direction, canonical and hreflang", () => {
    const facts = readPage(page({ lang: "en", dir: "ltr" }));
    const messages = checkPage({ ...facts, canonicals: [`${origin}/fa/p/1/old`], alternates: facts.alternates.filter((a) => a.hreflang !== "x-default") }, expectation)
      .map((p) => p.message);
    expect(messages).toEqual([
      "<html lang> is en, expected fa",
      "<html dir> is ltr, expected rtl",
      `canonical is ${origin}/fa/p/1/old, expected ${origin}/fa/p/1/lamp`,
      "no hreflang x-default",
    ]);
  });

  it("requires noindex where expected and indexability elsewhere", () => {
    const facts = readPage(page({ head: '<meta name="robots" content="noindex, follow">' }));
    expect(checkPage(facts, { ...expectation, indexable: false })).toEqual([]);
    expect(checkPage(facts, expectation).map((p) => p.message)).toContain('must be indexable, robots is "noindex, follow"');
    expect(checkPage(readPage(page()), { ...expectation, indexable: false }).map((p) => p.message)).toEqual(["must be noindex, robots is null"]);
  });

  it("warns about long titles, a missing h1 and og:title", () => {
    const facts = { ...readPage(page({ body: "" })), titles: ["x".repeat(80)], ogTitle: null };
    expect(checkPage(facts, expectation).map((p) => `${p.level}: ${p.message}`)).toEqual([
      "warning: title is 80 characters (search results show about 60)",
      "warning: expected one <h1>, found 0",
      "warning: no og:title",
    ]);
  });
});

describe("checkJsonLd", () => {
  const product = {
    "@context": "https://schema.org",
    "@type": "Product",
    name: "Lamp",
    sku: "L-1",
    image: [`${origin}/api/v1/media/k/1200.webp`],
    url: `${origin}/fa/p/1/lamp`,
    brand: { "@type": "Brand", name: "Casana" },
    offers: { "@type": "Offer", url: `${origin}/fa/p/1/lamp`, price: "3200000", priceCurrency: "IRR", availability: "https://schema.org/InStock" },
  };
  const crumbs = {
    "@context": "https://schema.org",
    "@type": "BreadcrumbList",
    itemListElement: [
      { "@type": "ListItem", position: 1, name: "Home", item: `${origin}/fa` },
      { "@type": "ListItem", position: 2, name: "Lamp" },
    ],
  };

  it("accepts a valid product and breadcrumbs, warning about merchant listing details", () => {
    const { problems, nodes } = checkJsonLd([JSON.stringify(product), JSON.stringify(crumbs)], "/fa/p/1", origin);
    expect(problems.filter((p) => p.level === "error")).toEqual([]);
    expect(problems.map((p) => p.message)).toEqual(["Offer without shippingDetails (merchant listings)", "Offer without hasMerchantReturnPolicy (merchant listings)"]);
    expect(nodes.map((n) => n["@type"])).toEqual(["Product", "Brand", "Offer", "BreadcrumbList", "ListItem", "ListItem"]);
  });

  it("finds broken JSON, missing properties and foreign or relative addresses", () => {
    const broken = {
      ...product,
      image: ["/relative.webp"],
      offers: { ...product.offers, price: "3,200,000", priceCurrency: "Rial", availability: "InStock" },
    };
    const messages = checkJsonLd(["{", JSON.stringify(broken), JSON.stringify({ ...crumbs, itemListElement: [{ position: 2, name: "", item: "https://other.test/" }, crumbs.itemListElement[1]] })], "/x", origin)
      .problems.filter((p) => p.level === "error")
      .map((p) => p.message);
    expect(messages).toEqual([
      "JSON-LD is not valid JSON",
      `Product.image "/relative.webp" is not an absolute address on ${origin}`,
      'Offer price "3,200,000" is not a plain number',
      'Offer priceCurrency "Rial" is not ISO 4217',
      'Offer availability "InStock" is not a schema.org value',
      "BreadcrumbList item 1 has position 2",
      "BreadcrumbList item 1 without name",
      `BreadcrumbList.item[1] "https://other.test/" is not an absolute address on ${origin}`,
    ]);
  });

  it("checks shipping details and the return policy of an offer", () => {
    const shipping = (currency: string, country = "IR") => ({
      "@type": "OfferShippingDetails",
      shippingRate: { "@type": "MonetaryAmount", value: "500000", currency },
      shippingDestination: [{ "@type": "DefinedRegion", addressCountry: country }],
    });
    const policy = { "@type": "MerchantReturnPolicy", applicableCountry: ["IR"], returnPolicyCategory: "https://schema.org/MerchantReturnFiniteReturnWindow", merchantReturnDays: 7 };
    const offer = (extra: object) => JSON.stringify({ ...product, offers: { ...product.offers, ...extra } });

    expect(checkJsonLd([offer({ shippingDetails: shipping("IRR"), hasMerchantReturnPolicy: policy })], "/fa/p/1", origin).problems).toEqual([]);
    const messages = checkJsonLd(
      [offer({ shippingDetails: [shipping("USD"), shipping("IRR", "Iran")], hasMerchantReturnPolicy: { ...policy, applicableCountry: "ir", merchantReturnDays: 0 } })],
      "/fa/p/1",
      origin,
    ).problems.map((p) => p.message);
    expect(messages).toEqual([
      'Offer shipping rate in "USD", price in "IRR"',
      'OfferShippingDetails destination "Iran" is not an ISO country',
      'MerchantReturnPolicy applicableCountry "ir" is not ISO countries',
      "MerchantReturnPolicy with a finite window but no merchantReturnDays",
    ]);
  });

  it("checks the site's search action, articles and videos", () => {
    const site = {
      "@context": "https://schema.org",
      "@graph": [
        { "@type": "OnlineStore", name: "Shop", url: `${origin}/fa` },
        { "@type": "WebSite", name: "Shop", url: `${origin}/fa`, potentialAction: { "@type": "SearchAction", target: { urlTemplate: `${origin}/fa/search?q=x` } } },
        { "@type": "BlogPosting", headline: "News", datePublished: "yesterday", author: { "@type": "Person", name: "Sara" } },
        { "@type": "VideoObject", name: "Demo", uploadDate: "2026-01-02T03:04:05Z", contentUrl: `${origin}/v.mp4` },
      ],
    };
    expect(checkJsonLd([JSON.stringify(site)], "/fa", origin).problems.map((p) => `${p.level}: ${p.message}`)).toEqual([
      "error: WebSite SearchAction without a {search_term_string} urlTemplate and query-input",
      'error: BlogPosting datePublished "yesterday" is not an ISO date',
      "warning: BlogPosting without image",
      "error: VideoObject without thumbnailUrl",
    ]);
  });

  it("accepts a list of nodes, each with its own context", () => {
    expect(checkJsonLd([JSON.stringify([crumbs, { ...crumbs }])], "/c", origin).problems).toEqual([]);
    expect(checkJsonLd([JSON.stringify([crumbs, { "@type": "ItemList", itemListElement: [] }])], "/c", origin).problems.map((p) => p.message)).toEqual([
      "JSON-LD without @context https://schema.org",
    ]);
  });

  it("collects nested typed nodes", () => {
    expect(things({ a: [{ "@type": "X", b: { "@type": "Y" } }, 1, null] }).map((t) => t["@type"])).toEqual(["X", "Y"]);
  });
});

describe("sitemaps", () => {
  const xml = `<?xml version="1.0"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">
    <url><loc>${origin}/fa/c/a</loc><xhtml:link rel="alternate" hreflang="en" href="${origin}/en/c/a"/></url>
    <url><loc>${origin}/en/c/a</loc></url></urlset>`;

  it("reads addresses with their alternates", () => {
    const { locs, alternates } = readSitemap(xml);
    expect(locs).toEqual([`${origin}/fa/c/a`, `${origin}/en/c/a`]);
    expect(alternates.get(`${origin}/fa/c/a`)).toEqual([`${origin}/en/c/a`]);
    expect(checkSitemap(xml, "s", origin)).toEqual([]);
  });

  it("finds repeated, foreign and broken entries", () => {
    expect(checkSitemap(xml.replace(`${origin}/en/c/a</loc>`, `${origin}/fa/c/a</loc>`), "s", origin).map((p) => p.message)).toEqual(["an address is listed twice"]);
    expect(checkSitemap(xml.replace(`href="${origin}/en`, 'href="http://x.test/en'), "s", origin).map((p) => p.message)).toEqual([
      `alternate http://x.test/en/c/a of ${origin}/fa/c/a is not on ${origin}`,
    ]);
    expect(checkSitemap("<urlset>", "s", origin).map((p) => p.message)).toEqual(["not well-formed XML"]);
  });
});

describe("checkFeed", () => {
  const item = (fields: Record<string, string>) =>
    `<item>${Object.entries(fields)
      .map(([k, v]) => `<g:${k}>${v}</g:${k}>`)
      .join("")}</item>`;
  const good = {
    id: "L-1",
    title: "Lamp",
    description: "A lamp",
    link: `${origin}/fa/p/1/lamp`,
    image_link: `${origin}/i.webp`,
    availability: "in_stock",
    price: "3200000 IRR",
    condition: "new",
    brand: "Casana",
  };
  const feed = (...items: string[]) => `<?xml version="1.0"?><rss version="2.0" xmlns:g="http://base.google.com/ns/1.0"><channel>${items.join("")}</channel></rss>`;

  it("accepts complete items and lists their links", () => {
    const result = checkFeed(feed(item(good), item({ ...good, id: "L-2", brand: "", identifier_exists: "no" })), "google", origin, "IRR");
    expect(result).toEqual({ problems: [], items: 2, links: [good.link, good.link] });
  });

  it("finds missing fields, repeated ids, wrong prices and foreign links", () => {
    const bad = item({ ...good, link: "https://other.test/p", price: "3.200.000 ریال", availability: "yes", brand: "" });
    const messages = checkFeed(feed(item(good), bad, item({ id: "L-1" })), "google", origin, "IRR").problems.map((p) => `${p.where}: ${p.message}`).sort();
    expect(messages).toEqual([
      "google item L-1: g:link https://other.test/p is not on https://shop.test",
      "google item L-1: g:availability yes is not a feed value",
      'google item L-1: g:price "3.200.000 ریال" is not "<amount> IRR"',
      "google item L-1: needs g:brand, g:gtin or g:mpn, else g:identifier_exists=no",
      "google item L-1: g:id repeats",
      "google item L-1: g:id repeats",
      ...["title", "description", "link", "image_link", "availability", "price", "condition"].map((n) => `google item L-1: no g:${n}`),
      "google item L-1: needs g:brand, g:gtin or g:mpn, else g:identifier_exists=no",
    ].sort());
  });
});

describe("headings of streamed pages", () => {
  it("count a fallback heading and its streamed replacement with the same text once", () => {
    expect(readPage(page({ body: '<h1>Blog</h1><div hidden><h1>Blog</h1></div>' })).h1Count).toBe(1);
    expect(readPage(page({ body: "<h1>Blog</h1><h1>News</h1>" })).h1Count).toBe(2);
  });
});
