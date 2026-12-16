import { connection } from "next/server";
import { getSitemapParts } from "@/lib/api/storefront";
import { siteUrl } from "@/lib/seo/config";
import { sitemapIndexXml } from "@/lib/seo/sitemap";

/**
 * The sitemap index robots.txt points to: one part per kind of page (/sitemaps/sitemap/{id}.xml) that has pages, the
 * products in as many parts as they need.
 */
export async function GET(): Promise<Response> {
  await connection();
  const parts = await getSitemapParts().catch(() => ({ productPages: 1, empty: [] }));
  return new Response(sitemapIndexXml(siteUrl(), parts.productPages, parts.empty), { headers: { "Content-Type": "application/xml; charset=utf-8", "Cache-Control": "public, max-age=3600" } });
}
