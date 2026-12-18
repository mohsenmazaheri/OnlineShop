import { lookupHeaders, parseProductPath, productRedirectTarget, type ProductPathParts } from "@/lib/catalog/product-path";
import { isLocale, type Locale } from "@/lib/i18n/config";

/**
 * The route that renders the shop's "not found" page with a real 404 status (it calls notFound() before anything
 * streams). The proxy rewrites unknown addresses to it, so the visitor keeps the address they asked for. A reserved
 * content slug in the API (PublicPathService.MissingRoute).
 */
export const missingRoute = "missing";

/** Folders of app/[locale] the app serves itself: no lookup (a test keeps this list equal to the folders). */
export const appRoutes = [
  "account", "admin", "cart", "checkout", "compare", "contact", "currency", "newsletter", "offline", "order", "search",
  "unsubscribe", missingRoute,
] as const;

/** Folders whose address names something in the catalogue or content (checked here, by the API or as a product). */
export const lookupRoutes = ["b", "blog", "c", "l", "p"] as const;

/**
 * What the proxy must do with a storefront path before the page renders:
 * - none: the app serves it (home, cart, account, …) or it is not a storefront page at all;
 * - missing: no route can serve it (a real 404 at once);
 * - ask: the API knows whether it exists (path after the locale, decoded, e.g. "c/phones/android");
 * - product: the product slug lookup decides (and redirects an old slug).
 */
export type PathCheck =
  | { kind: "none" }
  | { kind: "missing"; locale: Locale }
  | { kind: "ask"; locale: Locale; path: string }
  | { kind: "product"; locale: Locale; parts: ProductPathParts };

/** Sorts a path without any request (see {@link PathCheck}); malformed escapes count as missing. */
export function pathCheck(pathname: string): PathCheck {
  const match = /^\/([a-z]{2})(?:\/(.*))?$/.exec(pathname);
  if (!match || !isLocale(match[1])) return { kind: "none" };
  const locale = match[1];
  let segments: string[];
  try {
    segments = (match[2] ?? "").split("/").filter(Boolean).map((s) => decodeURIComponent(s));
  } catch {
    return { kind: "missing", locale }; // a broken escape names nothing
  }
  const [first, ...rest] = segments;
  if (first === undefined) return { kind: "none" };
  if ((appRoutes as readonly string[]).includes(first)) return { kind: "none" };

  const ask = (allowed: boolean): PathCheck => (allowed ? { kind: "ask", locale, path: segments.join("/") } : { kind: "missing", locale });
  switch (first) {
    case "p": {
      const parts = parseProductPath(pathname);
      return parts ? { kind: "product", locale, parts } : { kind: "missing", locale };
    }
    case "c":
      return ask(rest.length === 1 || rest.length === 2);
    case "b":
    case "l":
      return ask(rest.length === 1);
    case "blog":
      return rest.length === 0 ? { kind: "none" } : ask(rest.length === 1);
    default:
      // A single segment is a content page (/fa/about); deeper unknown paths match no route.
      return ask(rest.length === 0);
  }
}

/**
 * The page a product listing address asks for (c, b and l only; null: the first page or not a listing). The API
 * answers whether the listing reaches it, so a page past the end is a real 404 instead of an empty list.
 */
export function listingPage(path: string, search: string): number | null {
  if (!/^(c|b|l)\//.test(path)) return null;
  const value = new URLSearchParams(search).get("page");
  if (!value || !/^\d{1,6}$/.test(value)) return null;
  const page = Number(value);
  return page >= 2 ? page : null;
}

/** Where the proxy rewrites a missing address (the visitor's address stays in the browser). */
export function missingPath(locale: Locale): string {
  return `/${locale}/${missingRoute}`;
}

const timeoutMs = 2_000;
const foundTtlMs = 60_000;
const maxEntries = 2_000;

/**
 * Asks the API whether a storefront address exists (GET /api/v1/catalog/path-status): true, false, or null when the
 * API cannot tell in time (the page then decides, so a slow API never blocks the shop). Addresses that exist are
 * remembered for a minute (listing pages and their prefetches ask often); missing ones never, so a new category or
 * post is found at once.
 */
export function createPathStatusCache(apiBaseUrl: () => string, fetchImpl: typeof fetch = fetch, now: () => number = Date.now) {
  const found = new Map<string, number>();

  return async function exists(path: string, forwardedFor: string | null = null, page: number | null = null): Promise<boolean | null> {
    const key = page ? `${path}?page=${page}` : path;
    const expires = found.get(key);
    if (expires !== undefined && expires > now()) return true;
    try {
      const response = await fetchImpl(`${apiBaseUrl()}/api/v1/catalog/path-status?path=${encodeURIComponent(path)}${page ? `&page=${page}` : ""}`, {
        headers: lookupHeaders(forwardedFor),
        signal: AbortSignal.timeout(timeoutMs),
      });
      if (!response.ok) return null;
      const body = (await response.json()) as { exists?: unknown };
      if (typeof body.exists !== "boolean") return null;
      if (body.exists) {
        if (found.size >= maxEntries) found.clear();
        found.set(key, now() + foundTtlMs);
      } else {
        found.delete(key);
      }
      return body.exists;
    } catch {
      return null;
    }
  };
}

/** What the proxy answers for a storefront path: the page, a real 404 (rewrite) or a 301 to a product's current slug. */
export type PathAnswer = { kind: "page" } | { kind: "missing"; rewrite: string } | { kind: "redirect"; location: string };

export type PathLookups = {
  /** The product's slug in its language, false when there is no such product, null when unknown. */
  productSlug: (parts: ProductPathParts) => Promise<string | false | null>;
  /** Whether the address (and the listing page it asks for) exists, null when unknown. */
  exists: (path: string, page: number | null) => Promise<boolean | null>;
};

/**
 * Decides before the page renders (a streamed page cannot change its status): unknown addresses get a real 404, an
 * old or missing product slug a 301. When the API cannot tell, the page is rendered and decides itself.
 */
export async function answerPath(pathname: string, search: string, lookups: PathLookups): Promise<PathAnswer> {
  const check = pathCheck(pathname);
  switch (check.kind) {
    case "none":
      return { kind: "page" };
    case "missing":
      return { kind: "missing", rewrite: missingPath(check.locale) };
    case "ask":
      return (await lookups.exists(check.path, listingPage(check.path, search))) === false ? { kind: "missing", rewrite: missingPath(check.locale) } : { kind: "page" };
    case "product": {
      const slug = await lookups.productSlug(check.parts);
      if (slug === false) return { kind: "missing", rewrite: missingPath(check.locale) };
      const location = slug ? productRedirectTarget(check.parts, slug, search) : null;
      return location ? { kind: "redirect", location } : { kind: "page" };
    }
  }
}
