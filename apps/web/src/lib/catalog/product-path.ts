import { isLocale, type Locale } from "@/lib/i18n/config";

/** A product page's address: /{locale}/p/{number}/{slug} (docs/SEO-MARKETING.md §2). */
export function productPath(locale: string, number: number, slug: string): string {
  return slug ? `/${locale}/p/${number}/${encodeURIComponent(slug)}` : `/${locale}/p/${number}`;
}

export type ProductPathParts = { locale: Locale; number: number; slug: string };

/** The parts of a product address, or null for any other path. The slug comes back decoded ("" when missing). */
export function parseProductPath(pathname: string): ProductPathParts | null {
  const match = /^\/([a-z]{2})\/p\/(\d{1,15})(?:\/([^/]+))?\/?$/.exec(pathname);
  if (!match || !isLocale(match[1])) return null;
  let slug = match[3] ?? "";
  try {
    slug = decodeURIComponent(slug);
  } catch {
    // A broken escape is just a wrong slug: the redirect fixes it.
  }
  return { locale: match[1], number: Number(match[2]), slug };
}

/**
 * Where a product address must permanently redirect to: the same product with its current slug in that language
 * (renamed product, old or mistyped slug, missing slug). Null when the address is already right.
 */
export function productRedirectTarget(parts: ProductPathParts, currentSlug: string, search: string): string | null {
  if (!currentSlug || parts.slug === currentSlug) return null;
  return `${productPath(parts.locale, parts.number, currentSlug)}${search}`;
}

/**
 * Asks the API for the product's slug in a language: false when there is no such (published) product, so the proxy
 * answers a real 404; null when the API cannot be reached in time — the page itself then decides, so a slow API never
 * blocks the shop.
 */
/**
 * Headers of the proxy's lookups: the visitor's X-Forwarded-For (from the reverse proxy) goes along, so the API's rate
 * limit counts the visitor and not the web server, whose own budget the pages need.
 */
export function lookupHeaders(forwardedFor: string | null): Record<string, string> {
  return forwardedFor ? { Accept: "application/json", "X-Forwarded-For": forwardedFor } : { Accept: "application/json" };
}

/**
 * The product's current slug in the locale from the API: false when the product does not exist (404), null when the
 * API did not answer in time or failed (then the page renders and never shows a false 404).
 */
export async function fetchProductSlug(
  apiBase: string,
  parts: ProductPathParts,
  fetchImpl: typeof fetch = fetch,
  forwardedFor: string | null = null,
): Promise<string | false | null> {
  try {
    const response = await fetchImpl(`${apiBase}/api/v1/catalog/products/${parts.number}/slug?locale=${parts.locale}`, {
      headers: lookupHeaders(forwardedFor),
      signal: AbortSignal.timeout(2000),
    });
    if (response.status === 404) return false;
    if (!response.ok) return null;
    const body = (await response.json()) as { slug?: unknown };
    return typeof body.slug === "string" ? body.slug : null;
  } catch {
    return null;
  }
}
