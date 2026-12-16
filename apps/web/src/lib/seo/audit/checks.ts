/**
 * The SEO acceptance checklist (docs/SEO-MARKETING.md, end) as code: what one page's HTML, its JSON-LD, a sitemap and
 * a product feed must satisfy. Pure functions over parsed facts; site-audit.test.ts runs them against a running shop.
 * Errors fail the audit; warnings are printed (what search engines recommend but do not require).
 */

export type Problem = { level: "error" | "warning"; where: string; message: string };

export type PageFacts = {
  lang: string | null;
  dir: string | null;
  titles: string[];
  description: string | null;
  robots: string | null;
  canonicals: string[];
  alternates: { hreflang: string; href: string }[];
  ogTitle: string | null;
  h1Count: number;
  jsonLd: string[];
};

const rtlLocales = new Set(["fa", "ar"]);

/** The facts of a page's HTML (as served, before any script runs). */
export function readPage(html: string): PageFacts {
  const doc = new DOMParser().parseFromString(html, "text/html");
  const meta = (selector: string) => doc.querySelector(selector)?.getAttribute("content")?.trim() ?? null;
  return {
    lang: doc.documentElement.getAttribute("lang"),
    dir: doc.documentElement.getAttribute("dir"),
    titles: [...doc.querySelectorAll("title")].filter((t) => !t.closest("svg")).map((t) => t.textContent?.trim() ?? ""),
    description: meta('meta[name="description"]'),
    robots: meta('meta[name="robots"]'),
    canonicals: [...doc.querySelectorAll('link[rel="canonical"]')].map((l) => l.getAttribute("href") ?? ""),
    alternates: [...doc.querySelectorAll('link[rel="alternate"][hreflang]')].map((l) => ({
      hreflang: l.getAttribute("hreflang") ?? "",
      href: l.getAttribute("href") ?? "",
    })),
    ogTitle: meta('meta[property="og:title"]'),
    // A streamed page carries the Suspense fallback and its replacement: the same heading twice counts once.
    h1Count: new Set([...doc.querySelectorAll("h1")].map((h) => h.textContent?.trim())).size,
    jsonLd: [...doc.querySelectorAll('script[type="application/ld+json"]')].map((s) => s.textContent ?? ""),
  };
}

export type PageExpectation = {
  /** The address that was requested (absolute, on the shop's public origin). */
  url: string;
  locale: string;
  indexable: boolean;
  /** The canonical address an indexable page must name (default: the url without its query). */
  canonical?: string;
};

function isAbsoluteOn(origin: string, href: string): boolean {
  try {
    return new URL(href).origin === origin;
  } catch {
    return false;
  }
}

/** Title, description, robots, canonical, hreflang, lang/dir and h1 of one page. */
export function checkPage(facts: PageFacts, expected: PageExpectation): Problem[] {
  const problems: Problem[] = [];
  const where = new URL(expected.url).pathname + new URL(expected.url).search;
  const error = (message: string) => problems.push({ level: "error", where, message });
  const warning = (message: string) => problems.push({ level: "warning", where, message });
  const origin = new URL(expected.url).origin;

  if (facts.lang !== expected.locale) error(`<html lang> is ${facts.lang}, expected ${expected.locale}`);
  const dir = rtlLocales.has(expected.locale) ? "rtl" : "ltr";
  if (facts.dir !== dir) error(`<html dir> is ${facts.dir}, expected ${dir}`);
  if (facts.titles.length !== 1 || !facts.titles[0]) error(`expected one non-empty <title>, found ${JSON.stringify(facts.titles)}`);
  else if (facts.titles[0].length > 70) warning(`title is ${facts.titles[0].length} characters (search results show about 60)`);
  if (facts.h1Count !== 1) warning(`expected one <h1>, found ${facts.h1Count}`);

  const noindex = /\bnoindex\b/i.test(facts.robots ?? "");
  if (!expected.indexable) {
    if (!noindex) error(`must be noindex, robots is ${JSON.stringify(facts.robots)}`);
    for (const href of facts.canonicals) if (!isAbsoluteOn(origin, href)) error(`canonical ${href} is not an absolute address on ${origin}`);
    return problems;
  }

  if (noindex) error(`must be indexable, robots is ${JSON.stringify(facts.robots)}`);
  if (!facts.description) error("no meta description");
  else if (facts.description.length > 170) warning(`description is ${facts.description.length} characters (search results show about 155)`);
  if (!facts.ogTitle) warning("no og:title");

  const canonical = expected.canonical ?? expected.url.split("?")[0];
  if (facts.canonicals.length !== 1) error(`expected one canonical, found ${facts.canonicals.length}`);
  else if (facts.canonicals[0] !== canonical) error(`canonical is ${facts.canonicals[0]}, expected ${canonical}`);

  const languages = facts.alternates.map((a) => a.hreflang);
  if (new Set(languages).size !== languages.length) error(`hreflang repeats: ${languages.join(", ")}`);
  if (!languages.includes("x-default")) error("no hreflang x-default");
  const own = facts.alternates.find((a) => a.hreflang === expected.locale);
  if (!own) error(`no hreflang for its own language ${expected.locale}`);
  else if (own.href !== canonical) error(`hreflang ${expected.locale} is ${own.href}, expected the canonical ${canonical}`);
  for (const a of facts.alternates) if (!isAbsoluteOn(origin, a.href)) error(`hreflang ${a.hreflang} ${a.href} is not an absolute address on ${origin}`);
  return problems;
}

/** A schema.org node: an object with an @type (a string or a list). */
export type Thing = Record<string, unknown> & { "@type": string | string[] };

function isThing(value: unknown): value is Thing {
  return typeof value === "object" && value !== null && !Array.isArray(value) && "@type" in value;
}

function typesOf(thing: Thing): string[] {
  return Array.isArray(thing["@type"]) ? thing["@type"] : [thing["@type"]];
}

/** Every typed node in the JSON-LD, nested ones included (offers, variants, breadcrumbs, …). */
export function things(value: unknown, found: Thing[] = []): Thing[] {
  if (Array.isArray(value)) {
    for (const v of value) things(v, found);
  } else if (typeof value === "object" && value !== null) {
    if (isThing(value)) found.push(value);
    for (const v of Object.values(value)) things(v, found);
  }
  return found;
}

const availability = new Set(
  ["InStock", "OutOfStock", "PreOrder", "BackOrder", "Discontinued", "LimitedAvailability", "SoldOut", "InStoreOnly", "OnlineOnly"].map(
    (a) => `https://schema.org/${a}`,
  ),
);
const returnCategories = new Set(
  ["MerchantReturnFiniteReturnWindow", "MerchantReturnNotPermitted", "MerchantReturnUnlimitedWindow", "MerchantReturnUnspecified"].map((v) => `https://schema.org/${v}`),
);

function text(value: unknown): boolean {
  return typeof value === "string" && value.trim().length > 0;
}

function isoDate(value: unknown): boolean {
  return typeof value === "string" && !Number.isNaN(Date.parse(value)) && /^\d{4}-\d{2}-\d{2}/.test(value);
}

/**
 * Google's required (errors) and recommended (warnings) properties for the types the shop writes, and absolute
 * addresses on the shop's origin for its own pages. Returns the problems and the parsed nodes.
 */
export function checkJsonLd(blocks: string[], where: string, origin: string): { problems: Problem[]; nodes: Thing[] } {
  const problems: Problem[] = [];
  const error = (message: string) => problems.push({ level: "error", where, message });
  const warning = (message: string) => problems.push({ level: "warning", where, message });
  const nodes: Thing[] = [];
  for (const block of blocks) {
    let data: unknown;
    try {
      data = JSON.parse(block);
    } catch {
      error("JSON-LD is not valid JSON");
      continue;
    }
    // A block is one node (maybe with an @graph) or a list of nodes, each with its own context.
    for (const top of Array.isArray(data) ? data : [data])
      if ((top as { "@context"?: unknown })?.["@context"] !== "https://schema.org") error("JSON-LD without @context https://schema.org");
    things(data, nodes);
  }
  const absolute = (type: string, name: string, value: unknown) => {
    if (value === undefined) return;
    const values = Array.isArray(value) ? value : [value];
    for (const v of values) if (typeof v !== "string" || !isAbsoluteOn(origin, v)) error(`${type}.${name} ${JSON.stringify(v)} is not an absolute address on ${origin}`);
  };

  for (const node of nodes) {
    for (const type of typesOf(node)) {
      switch (type) {
        case "Product":
        case "ProductGroup": {
          if (!text(node.name)) error(`${type} without name`);
          if (type === "Product" && !node.offers) error(`${type} ${String(node.name)} without offers`);
          if (type === "ProductGroup" && !Array.isArray(node.hasVariant)) error("ProductGroup without hasVariant");
          if (type === "ProductGroup" && !text(node.productGroupID)) error("ProductGroup without productGroupID");
          const images = Array.isArray(node.image) ? node.image : node.image ? [node.image] : [];
          if (images.length === 0) error(`${type} ${String(node.name)} without image`);
          absolute(type, "image", node.image);
          absolute(type, "url", node.url);
          if (!node.brand && type === "Product") warning(`${String(node.name)}: no brand`);
          if (type === "Product" && !text(node.sku)) warning(`${String(node.name)}: no sku`);
          break;
        }
        case "Offer": {
          if (typeof node.price !== "string" && typeof node.price !== "number") error("Offer without price");
          else if (!/^\d+(\.\d+)?$/.test(String(node.price))) error(`Offer price ${JSON.stringify(node.price)} is not a plain number`);
          if (!/^[A-Z]{3}$/.test(String(node.priceCurrency))) error(`Offer priceCurrency ${JSON.stringify(node.priceCurrency)} is not ISO 4217`);
          if (!availability.has(String(node.availability))) error(`Offer availability ${JSON.stringify(node.availability)} is not a schema.org value`);
          absolute("Offer", "url", node.url);
          if (!node.shippingDetails) warning("Offer without shippingDetails (merchant listings)");
          if (!node.hasMerchantReturnPolicy) warning("Offer without hasMerchantReturnPolicy (merchant listings)");
          // Shipping is charged in the offer's currency (both go through the same conversion).
          for (const details of Array.isArray(node.shippingDetails) ? node.shippingDetails : node.shippingDetails ? [node.shippingDetails] : []) {
            const currency = isThing(details) && isThing(details.shippingRate) ? details.shippingRate.currency : undefined;
            if (currency !== undefined && currency !== node.priceCurrency) error(`Offer shipping rate in ${JSON.stringify(currency)}, price in ${JSON.stringify(node.priceCurrency)}`);
          }
          break;
        }
        case "OfferShippingDetails": {
          const rate = isThing(node.shippingRate) ? node.shippingRate : null;
          if (!rate || !/^\d+(\.\d+)?$/.test(String(rate.value))) error(`OfferShippingDetails rate ${JSON.stringify(rate?.value)} is not a plain number`);
          if (rate && !/^[A-Z]{3}$/.test(String(rate.currency))) error(`OfferShippingDetails currency ${JSON.stringify(rate.currency)} is not ISO 4217`);
          const destinations = Array.isArray(node.shippingDestination) ? node.shippingDestination : node.shippingDestination ? [node.shippingDestination] : [];
          if (destinations.length === 0) error("OfferShippingDetails without shippingDestination");
          for (const place of destinations)
            if (!isThing(place) || !/^[A-Z]{2}$/.test(String(place.addressCountry))) error(`OfferShippingDetails destination ${JSON.stringify(isThing(place) ? place.addressCountry : place)} is not an ISO country`);
          break;
        }
        case "MerchantReturnPolicy": {
          const countries = Array.isArray(node.applicableCountry) ? node.applicableCountry : [node.applicableCountry];
          if (countries.length === 0 || countries.some((c) => !/^[A-Z]{2}$/.test(String(c)))) error(`MerchantReturnPolicy applicableCountry ${JSON.stringify(node.applicableCountry)} is not ISO countries`);
          if (!returnCategories.has(String(node.returnPolicyCategory))) error(`MerchantReturnPolicy returnPolicyCategory ${JSON.stringify(node.returnPolicyCategory)} is not a schema.org value`);
          else if (String(node.returnPolicyCategory).endsWith("FiniteReturnWindow") && !(Number(node.merchantReturnDays) > 0))
            error("MerchantReturnPolicy with a finite window but no merchantReturnDays");
          break;
        }
        case "AggregateRating": {
          const value = Number(node.ratingValue);
          if (!(value >= 1 && value <= 5)) error(`AggregateRating ratingValue ${JSON.stringify(node.ratingValue)} outside 1–5`);
          if (!(Number(node.reviewCount ?? node.ratingCount) > 0)) error("AggregateRating without a positive reviewCount");
          break;
        }
        case "Review":
          if (!isThing(node.author) || !text(node.author.name)) error("Review without author name");
          if (!isThing(node.reviewRating)) error("Review without reviewRating");
          break;
        case "BreadcrumbList": {
          const items = Array.isArray(node.itemListElement) ? node.itemListElement : [];
          if (items.length === 0) error("BreadcrumbList without items");
          items.forEach((item: unknown, i: number) => {
            const crumb = item as Record<string, unknown>;
            if (crumb.position !== i + 1) error(`BreadcrumbList item ${i + 1} has position ${JSON.stringify(crumb.position)}`);
            if (!text(crumb.name)) error(`BreadcrumbList item ${i + 1} without name`);
            // Only the last crumb (the page itself) may leave out its address.
            if (crumb.item === undefined ? i < items.length - 1 : true) absolute("BreadcrumbList", `item[${i + 1}]`, crumb.item);
          });
          break;
        }
        case "ItemList": {
          const items = Array.isArray(node.itemListElement) ? node.itemListElement : [];
          items.forEach((item: unknown, i: number) => {
            const entry = item as Record<string, unknown>;
            if (entry.position !== i + 1) error(`ItemList item ${i + 1} has position ${JSON.stringify(entry.position)}`);
            absolute("ItemList", `item[${i + 1}].url`, entry.url);
          });
          break;
        }
        case "BlogPosting":
        case "Article":
          if (!text(node.headline)) error(`${type} without headline`);
          if (!isoDate(node.datePublished)) error(`${type} datePublished ${JSON.stringify(node.datePublished)} is not an ISO date`);
          if (!isThing(node.author) || !text(node.author.name)) error(`${type} without author name`);
          if (!node.image) warning(`${type} without image`);
          break;
        case "VideoObject":
          if (!text(node.name)) error("VideoObject without name");
          if (!text(node.thumbnailUrl)) error("VideoObject without thumbnailUrl");
          if (!isoDate(node.uploadDate)) error(`VideoObject uploadDate ${JSON.stringify(node.uploadDate)} is not an ISO date`);
          absolute("VideoObject", "contentUrl", node.contentUrl);
          break;
        case "WebSite": {
          if (!text(node.name)) error("WebSite without name");
          absolute("WebSite", "url", node.url);
          const action = node.potentialAction as Record<string, unknown> | undefined;
          const template = (action?.target as Record<string, unknown> | undefined)?.urlTemplate;
          if (action && (typeof template !== "string" || !template.includes("{search_term_string}") || action["query-input"] !== "required name=search_term_string"))
            error("WebSite SearchAction without a {search_term_string} urlTemplate and query-input");
          break;
        }
        case "Organization":
        case "OnlineStore":
          if (!text(node.name)) error(`${type} without name`);
          absolute(type, "url", node.url);
          break;
      }
    }
  }
  return { problems, nodes };
}

/** The <loc> addresses of a sitemap or sitemap index, with each URL's hreflang alternates. */
export function readSitemap(xml: string): { locs: string[]; alternates: Map<string, string[]> } {
  const doc = new DOMParser().parseFromString(xml, "application/xml");
  const locs: string[] = [];
  const alternates = new Map<string, string[]>();
  for (const entry of [...doc.getElementsByTagName("url"), ...doc.getElementsByTagName("sitemap")]) {
    const loc = entry.getElementsByTagName("loc")[0]?.textContent?.trim();
    if (!loc) continue;
    locs.push(loc);
    alternates.set(
      loc,
      [...entry.getElementsByTagNameNS("http://www.w3.org/1999/xhtml", "link")].map((l) => l.getAttribute("href") ?? ""),
    );
  }
  return { locs, alternates };
}

/** A sitemap's addresses are absolute on the shop's origin, unique, and so are their alternates. */
export function checkSitemap(xml: string, where: string, origin: string): Problem[] {
  const problems: Problem[] = [];
  if (new DOMParser().parseFromString(xml, "application/xml").getElementsByTagName("parsererror").length > 0)
    return [{ level: "error", where, message: "not well-formed XML" }];
  const { locs, alternates } = readSitemap(xml);
  if (locs.length === 0) problems.push({ level: "warning", where, message: "no addresses (an empty part)" });
  if (new Set(locs).size !== locs.length) problems.push({ level: "error", where, message: "an address is listed twice" });
  for (const loc of locs) {
    if (!isAbsoluteOn(origin, loc)) problems.push({ level: "error", where, message: `${loc} is not an absolute address on ${origin}` });
    for (const href of alternates.get(loc) ?? [])
      if (!isAbsoluteOn(origin, href)) problems.push({ level: "error", where, message: `alternate ${href} of ${loc} is not on ${origin}` });
  }
  return problems;
}

const g = "http://base.google.com/ns/1.0";
const feedAvailability = new Set(["in stock", "out of stock", "preorder", "backorder", "in_stock", "out_of_stock"]);

/**
 * A Google/Meta product feed (RSS 2.0 with the g: namespace): every item has what Google Merchant Center requires
 * (id, title, description, link, image_link, availability, price, condition, and brand/gtin/mpn or
 * identifier_exists=no), unique ids, links on the shop's origin and prices in the feed's currency.
 */
export function checkFeed(xml: string, where: string, origin: string, currency: string): { problems: Problem[]; items: number; links: string[] } {
  const problems: Problem[] = [];
  const doc = new DOMParser().parseFromString(xml, "application/xml");
  if (doc.getElementsByTagName("parsererror").length > 0) return { problems: [{ level: "error", where, message: "not well-formed XML" }], items: 0, links: [] };
  const items = [...doc.getElementsByTagName("item")];
  const ids = new Set<string>();
  const links: string[] = [];
  items.forEach((item, index) => {
    const value = (name: string) => item.getElementsByTagNameNS(g, name)[0]?.textContent?.trim() ?? "";
    const id = value("id");
    const at = `${where} item ${id || index + 1}`;
    const error = (message: string) => problems.push({ level: "error", where: at, message });
    if (!id) error("no g:id");
    else if (ids.has(id)) error("g:id repeats");
    ids.add(id);
    for (const name of ["title", "description", "link", "image_link", "availability", "price", "condition"]) if (!value(name)) error(`no g:${name}`);
    if (value("title").length > 150) error("g:title longer than 150 characters");
    if (value("description").length > 5000) error("g:description longer than 5000 characters");
    for (const name of ["link", "image_link"]) if (value(name) && !isAbsoluteOn(origin, value(name))) error(`g:${name} ${value(name)} is not on ${origin}`);
    if (value("availability") && !feedAvailability.has(value("availability"))) error(`g:availability ${value("availability")} is not a feed value`);
    for (const name of ["price", "sale_price"]) {
      const price = value(name);
      if (price && !new RegExp(`^\\d+(\\.\\d+)? ${currency}$`).test(price)) error(`g:${name} "${price}" is not "<amount> ${currency}"`);
    }
    if (!value("brand") && !value("gtin") && !value("mpn") && value("identifier_exists") !== "no") error("needs g:brand, g:gtin or g:mpn, else g:identifier_exists=no");
    if (value("link")) links.push(value("link"));
  });
  return { problems, items: items.length, links };
}
