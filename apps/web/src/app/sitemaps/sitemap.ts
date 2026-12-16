import type { MetadataRoute } from "next";
import { getSitemapEntries } from "@/lib/api/storefront";
import { allSitemapIds, buildSitemap, entriesSitemap, sitemapKinds, sitemapPart } from "@/lib/seo/sitemap";
import { siteUrl } from "@/lib/seo/config";
import { loadStore } from "@/lib/store/load";

/** The parts of the sitemap index at /sitemap.xml: /sitemaps/sitemap/{id}.xml (products in pages: products-2, …). */
export function generateSitemaps() {
  return allSitemapIds.map((id) => ({ id }));
}

/**
 * One part: the home and blog pages, or the products (with images and videos), categories, brands, landing pages, blog
 * posts or content pages in every language they are translated into. Read per request (the store's languages and the
 * catalog are runtime data).
 */
export default async function sitemap({ id }: { id: Promise<string> }): Promise<MetadataRoute.Sitemap> {
  const part = sitemapPart(await id);
  const store = await loadStore();
  if (!part) return buildSitemap(["/", "/blog", "/contact"], store.locales, store.defaultLocale);
  const entries = await getSitemapEntries(sitemapKinds[part.kind], part.page).catch(() => []);
  return entriesSitemap(entries, store.defaultLocale, siteUrl());
}
