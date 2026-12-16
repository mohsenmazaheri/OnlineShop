// @vitest-environment jsdom
/**
 * SEO audit of a running shop (docs/SEO-MARKETING.md, acceptance checklist): every page in the sitemap, the pages that
 * must stay out of the index, unknown addresses (real 404s), JSON-LD against Google's required properties and the
 * visible price/stock of the API, robots.txt, the sitemaps and the product feeds.
 *
 * Runs only with SEO_AUDIT_URL (the shop's address, e.g. http://localhost:3000); the web must run with SITE_URL set to
 * that address and SEO_ALLOW_INDEXING=true (otherwise every page is noindex by design). Without it the test is skipped.
 *   SEO_AUDIT_URL=http://localhost:3000 npx vitest run src/lib/seo/audit/site-audit.test.ts
 */
import { describe, expect, it } from "vitest";
import { convertAmount, isIsoCurrency, resolveDisplayCurrency, type CurrencySettings, type DisplayCurrency } from "@/lib/currency/display";
import { checkFeed, checkJsonLd, checkPage, checkSitemap, readPage, readSitemap, type Problem, type Thing } from "./checks";

const base = process.env.SEO_AUDIT_URL?.replace(/\/+$/, "");
// An HTML-limited bot for Next.js: metadata comes in <head>, as Bing, social previews and verifiers read it.
const bot = "Mozilla/5.0 (compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm)";

type Answer = { status: number; text: string; headers: Headers };

async function get(path: string): Promise<Answer> {
  const response = await fetch(`${base}${path}`, { headers: { "User-Agent": bot }, redirect: "manual" });
  return { status: response.status, text: await response.text(), headers: response.headers };
}

/** Runs the work for every item, a few at a time. */
async function each<T>(items: T[], work: (item: T) => Promise<void>, parallel = 4) {
  const queue = [...items];
  await Promise.all(Array.from({ length: parallel }, async () => {
    for (let item = queue.shift(); item !== undefined; item = queue.shift()) await work(item);
  }));
}

/** The schema.org types each kind of page must carry. */
function requiredTypes(path: string): string[][] {
  if (/^\/[a-z]{2}$/.test(path)) return [["OnlineStore"], ["WebSite"]];
  if (/^\/[a-z]{2}\/p\//.test(path)) return [["Product", "ProductGroup"], ["BreadcrumbList"]];
  if (/^\/[a-z]{2}\/(c|b|l)\//.test(path)) return [["ItemList"], ["BreadcrumbList"]];
  if (/^\/[a-z]{2}\/blog\/.+/.test(path)) return [["BlogPosting"], ["BreadcrumbList"]];
  if (/^\/[a-z]{2}\/contact$/.test(path)) return [["ContactPage"]];
  return [];
}

type StoreInfo = { defaultLocale: string; locales: string[]; currency: string };
type Offer = { price: number; inStock: boolean };
type ProductDetail = Offer & { sku: string; variants: (Offer & { sku: string })[] };

/**
 * The JSON-LD offers must show the API's price and stock as the page does: converted to the language's display currency
 * (a visitor without a currency cookie), or the base price when that currency is not ISO 4217 (IRT).
 */
function compareOffers(nodes: Thing[], product: ProductDetail, money: DisplayCurrency, where: string): Problem[] {
  const currency = isIsoCurrency(money.code) ? money.code : money.base;
  const priceOf = (price: number) => (isIsoCurrency(money.code) ? convertAmount(price, money) : price);
  const problems: Problem[] = [];
  const offerOf = (thing: Thing | undefined) => (thing?.offers ?? null) as Record<string, unknown> | null;
  const expected = product.variants.length > 0 ? product.variants : [product];
  for (const item of expected) {
    const node = nodes.find((n) => n["@type"] === "Product" && n.sku === item.sku);
    const offer = offerOf(node);
    if (!offer) {
      problems.push({ level: "error", where, message: `no Product with an offer for sku ${item.sku}` });
      continue;
    }
    if (Number(offer.price) !== priceOf(item.price))
      problems.push({ level: "error", where, message: `${item.sku}: JSON-LD price ${String(offer.price)}, the page shows ${priceOf(item.price)} ${currency}` });
    if (offer.priceCurrency !== currency) problems.push({ level: "error", where, message: `${item.sku}: JSON-LD currency ${String(offer.priceCurrency)}, the page's is ${currency}` });
    const inStock = offer.availability === "https://schema.org/InStock";
    if (inStock !== item.inStock) problems.push({ level: "error", where, message: `${item.sku}: JSON-LD says ${inStock ? "in" : "out of"} stock, the API the opposite` });
  }
  return problems;
}

describe.skipIf(!base)("SEO audit of a running shop", () => {
  it("meets the acceptance checklist on every public page, in the sitemaps and the feeds", async () => {
    const problems: Problem[] = [];
    const add = (found: Problem[]) => problems.push(...found);
    const error = (where: string, message: string): void => {
      problems.push({ level: "error", where, message });
    };
    const origin = new URL(base!).origin;
    const store = JSON.parse((await get("/api/v1/store")).text) as StoreInfo;
    const currencies = JSON.parse((await get("/api/v1/currencies")).text) as CurrencySettings;
    const home = `/${store.defaultLocale}`;

    // robots.txt: open, with the sitemap; private pages closed.
    const robots = await get("/robots.txt");
    if (/^Disallow: \/$/m.test(robots.text)) throw new Error("Indexing is off: run the web with SEO_ALLOW_INDEXING=true for the audit.");
    if (!robots.text.includes(`Sitemap: ${origin}/sitemap.xml`)) error("/robots.txt", `no "Sitemap: ${origin}/sitemap.xml"`);
    for (const path of ["/*/cart", "/*/checkout", "/*/account", "/*/admin", "/*/search", "/api/"])
      if (!robots.text.includes(`Disallow: ${path}`)) error("/robots.txt", `does not close ${path}`);

    // Sitemaps: the index, each part, and every page they list.
    const index = await get("/sitemap.xml");
    add(checkSitemap(index.text, "/sitemap.xml", origin));
    const pages: string[] = [];
    for (const part of readSitemap(index.text).locs) {
      const path = new URL(part).pathname;
      const answer = await get(path);
      if (answer.status !== 200) error(path, `status ${answer.status}`);
      add(checkSitemap(answer.text, path, origin));
      pages.push(...readSitemap(answer.text).locs);
    }
    if (pages.length === 0) error("/sitemap.xml", "lists no pages");

    // Every listed page: indexable, canonical = its own address, complete head and valid JSON-LD.
    const typesSeen = new Map<string, number>();
    await each(pages, async (url) => {
      const { pathname, search } = new URL(url);
      const path = pathname + search;
      const answer = await get(path);
      if (answer.status !== 200) return error(path, `status ${answer.status} for a page in the sitemap`);
      if (/noindex/i.test(answer.headers.get("x-robots-tag") ?? "")) error(path, "X-Robots-Tag noindex");
      const facts = readPage(answer.text);
      const locale = pathname.split("/")[1];
      add(checkPage(facts, { url, locale, indexable: true }));
      const { problems: found, nodes } = checkJsonLd(facts.jsonLd, path, origin);
      add(found);
      for (const node of nodes) for (const type of [node["@type"]].flat()) typesSeen.set(type, (typesSeen.get(type) ?? 0) + 1);
      for (const choices of requiredTypes(decodeURIComponent(pathname)))
        if (!nodes.some((n) => choices.includes(String(n["@type"])))) error(path, `no ${choices.join(" or ")} JSON-LD`);
      const product = /^\/[a-z]{2}\/p\/(\d+)/.exec(pathname);
      if (product) {
        const api = await get(`/api/v1/catalog/products/${product[1]}?locale=${locale}`);
        if (api.status !== 200) return error(path, `the product API answers ${api.status} (raise RateLimiting__PermitPerWindow for the audit)`);
        add(compareOffers(nodes, JSON.parse(api.text) as ProductDetail, resolveDisplayCurrency(currencies, locale, null), path));
      }
    });

    // Pages that must stay out of the index.
    const listing = pages.map((u) => new URL(u)).find((u) => u.pathname.startsWith(`${home}/c/`));
    const outOfIndex = [`${home}/search?q=a`, `${home}/compare`, `${home}/cart`, `${home}/checkout`, `${home}/account/login`];
    if (listing) outOfIndex.push(`${listing.pathname}?sort=price_asc`, `${listing.pathname}?stock=1`);
    await each(outOfIndex, async (path) => {
      const answer = await get(path);
      if (answer.status !== 200) return error(path, `status ${answer.status}`);
      const facts = readPage(answer.text);
      add(checkPage(facts, { url: `${origin}${path}`, locale: store.defaultLocale, indexable: false }));
      // A filtered or sorted listing names the plain list as canonical.
      if (listing && path.startsWith(listing.pathname) && facts.canonicals[0] !== `${origin}${listing.pathname}`)
        error(path, `canonical ${facts.canonicals[0]} is not the plain list ${origin}${listing.pathname}`);
    });

    // Unknown addresses: a real 404 with noindex. (Next 16 serves notFound() as a shell that the browser fills with the
    // shop's not-found page in the address's language; there is no server HTML to check beyond the head.)
    const missing = ["/c/no-such-category", "/c/no-such-category/sub", "/b/no-such-brand", "/l/no-such-page", "/blog/no-such-post", "/no-such-page", "/p/999999999", "/p/abc", "/a/b/c"];
    // A listing's page past its end is missing too (the API counts the plain listing).
    const pastTheEnd = listing ? [`${listing.pathname}?page=9999`] : [];
    await each(
      [...store.locales.flatMap((locale) => missing.map((path) => ({ path: `/${locale}${path}` }))), ...pastTheEnd.map((path) => ({ path }))],
      async ({ path }) => {
        const answer = await get(path);
        if (answer.status !== 404) return error(path, `status ${answer.status}, expected 404`);
        const facts = readPage(answer.text);
        if (!/noindex/i.test(facts.robots ?? "")) error(path, "404 page without noindex");
      },
    );

    // Product feeds (Google, Meta) in every language, in the shop's currency; a few of their links must answer.
    const feedCurrency = store.currency === "IRT" ? "IRR" : store.currency;
    let feedItems = 0;
    for (const key of ["google", "meta"]) {
      for (const locale of store.locales) {
        const path = `/api/v1/feeds/${key}/${locale}/${store.currency}.xml`;
        const answer = await get(path);
        if (answer.status === 404) {
          problems.push({ level: "warning", where: path, message: "feed is off" });
          continue;
        }
        if (answer.status !== 200) {
          error(path, `status ${answer.status}`);
          continue;
        }
        const { problems: found, items, links } = checkFeed(answer.text, path, origin, feedCurrency);
        add(found);
        feedItems += items;
        if (items === 0) error(path, "no items");
        await each(links.slice(0, 3), async (link) => {
          const target = new URL(link);
          const page = await get(target.pathname + target.search);
          if (page.status !== 200) error(path, `item link ${link} answers ${page.status}`);
        });
      }
    }

    const errors = problems.filter((p) => p.level === "error");
    const warnings = problems.filter((p) => p.level === "warning");
    const summary = (list: Problem[]) => {
      // Repeated messages (the same warning on 100 products) are counted once with an example page.
      const groups = new Map<string, { count: number; where: string }>();
      for (const p of list) {
        const key = p.message.replace(/\d{3,}/g, "N");
        const group = groups.get(key) ?? { count: 0, where: p.where };
        groups.set(key, { ...group, count: group.count + 1 });
      }
      return [...groups].map(([message, g]) => `  ${g.count}× ${message} (e.g. ${g.where})`).join("\n");
    };
    console.log(
      [
        `SEO audit of ${base}: ${pages.length} sitemap pages, ${outOfIndex.length} noindex pages, ${missing.length * store.locales.length + pastTheEnd.length} unknown addresses, ${feedItems} feed items`,
        `JSON-LD types: ${[...typesSeen].map(([t, n]) => `${t} ${n}`).join(", ")}`,
        `Errors (${errors.length}):\n${summary(errors)}`,
        `Warnings (${warnings.length}):\n${summary(warnings)}`,
      ].join("\n"),
    );
    expect(errors.map((e) => `${e.where}: ${e.message}`)).toEqual([]);
  }, 900_000);
});
