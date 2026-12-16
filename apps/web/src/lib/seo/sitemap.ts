import type { MetadataRoute } from "next";
import type { SitemapKind } from "@/lib/api/storefront";
import type { Locale } from "@/lib/i18n/config";
import { buildAlternates } from "./config";

/**
 * One sitemap entry per page and locale, each listing its hreflang alternates.
 * @param paths paths after the locale ("/" for the home page)
 */
export function buildSitemap(
  paths: readonly string[],
  locales: readonly Locale[],
  fallbackLocale: Locale,
  env: Record<string, string | undefined> = process.env,
): MetadataRoute.Sitemap {
  return paths.flatMap((path) =>
    locales.map((locale) => {
      const alternates = buildAlternates(path, locale, locales, fallbackLocale, env);
      return {
        url: alternates.canonical as string,
        alternates: { languages: alternates.languages as Record<string, string> },
      };
    }),
  );
}

/** A page of the API's sitemap data (one per page, with its address in each translated language). */
export type SitemapSource = {
  links: { locale: string; path: string }[];
  modifiedUtc: string;
  images: string[];
  videos: { url: string; posterUrl: string | null; title: string; description: string | null; durationSeconds: number | null }[];
};

/** The sitemap index's parts: home pages, then one sitemap per kind of page. */
export const sitemapIds = ["pages", "products", "categories", "brands", "landing", "posts", "content"] as const;
export type SitemapId = (typeof sitemapIds)[number];

/** The API's kind of page each part lists. */
export const sitemapKinds: Record<Exclude<SitemapId, "pages">, SitemapKind> = {
  products: "Products",
  categories: "Categories",
  brands: "Brands",
  landing: "Landing",
  posts: "Posts",
  content: "Pages",
};

/** The most product sitemaps (the API's SitemapService.MaxProductPages): "products", then "products-2" and on. */
export const maxProductPages = 50;

/** The id of a product sitemap page: the first keeps its old address ("products"). */
export const productPageId = (page: number) => (page === 1 ? "products" : `products-${page}`);

/** Every part the storefront serves (fixed when it is built): the kinds and the further product pages. */
export const allSitemapIds: readonly string[] = [
  ...sitemapIds,
  ...Array.from({ length: maxProductPages - 1 }, (_, i) => productPageId(i + 2)),
];

/** The kind and page a part shows; null for the home pages ("pages") and anything unknown. */
export function sitemapPart(id: string): { kind: Exclude<SitemapId, "pages">; page: number } | null {
  const match = /^products-(\d+)$/.exec(id);
  if (match) {
    const page = Number(match[1]);
    return page >= 2 && page <= maxProductPages ? { kind: "products", page } : null;
  }
  return id !== "pages" && (sitemapIds as readonly string[]).includes(id) ? { kind: id as Exclude<SitemapId, "pages">, page: 1 } : null;
}

/**
 * The sitemap index (docs/SEO-MARKETING.md §6): the address of every part, the products in as many pages as they need.
 * @param productPages how many product sitemaps there are (the API's /catalog/sitemap)
 * @param empty the kinds without any page: left out (search engines report an empty sitemap; the home pages always stay)
 */
export function sitemapIndexXml(site: string, productPages = 1, empty: readonly string[] = []): string {
  const pages = Math.min(Math.max(1, Math.floor(productPages)), maxProductPages);
  const ids = sitemapIds
    .filter((id) => id === "pages" || !empty.includes(sitemapKinds[id]))
    .flatMap((id) => (id === "products" ? Array.from({ length: pages }, (_, i) => productPageId(i + 1)) : [id]));
  const parts = ids.map((id) => `  <sitemap><loc>${site}/sitemaps/sitemap/${id}.xml</loc></sitemap>`).join("\n");
  return `<?xml version="1.0" encoding="UTF-8"?>\n<sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${parts}\n</sitemapindex>\n`;
}

/**
 * One sitemap entry per page and language it is translated into, each listing the page's other languages (and
 * x-default, the default language). Products carry their images and videos; a video needs a thumbnail, so one without
 * a poster or image is left out of the video extension.
 */
export function entriesSitemap(pages: readonly SitemapSource[], defaultLocale: string, site: string): MetadataRoute.Sitemap {
  const url = (locale: string, path: string) => `${site}/${locale}/${path.split("/").map(encodeURIComponent).join("/")}`;
  const absolute = (path: string) => (/^https?:\/\//.test(path) ? path : `${site}${path.startsWith("/") ? "" : "/"}${path}`);
  return pages.flatMap((page) => {
    const languages: Record<string, string> = Object.fromEntries(page.links.map((l) => [l.locale, url(l.locale, l.path)]));
    const fallback = page.links.find((l) => l.locale === defaultLocale) ?? page.links[0];
    if (fallback) languages["x-default"] = url(fallback.locale, fallback.path);
    const images = page.images.map(absolute);
    const videos = page.videos
      .filter((v) => v.posterUrl)
      .map((v) => ({
        title: v.title,
        thumbnail_loc: absolute(v.posterUrl!),
        description: (v.description || v.title).slice(0, 2048),
        content_loc: absolute(v.url),
        ...(v.durationSeconds ? { duration: Math.round(v.durationSeconds) } : {}),
      }));
    return page.links.map((link) => ({
      url: url(link.locale, link.path),
      lastModified: page.modifiedUtc,
      alternates: { languages },
      ...(images.length > 0 ? { images } : {}),
      ...(videos.length > 0 ? { videos } : {}),
    }));
  });
}
