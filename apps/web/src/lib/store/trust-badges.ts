/**
 * Trust seals (eNamad, Samandehi): the issuer's own image and check page, which must load from the issuer's server for
 * the seal to count. Only these hosts are allowed, the same list as the API's TrustBadgeRules; the CSP's img-src allows
 * exactly them (lib/security/headers.ts).
 */
export const trustBadgeHosts = ["trustseal.enamad.ir", "logo.samandehi.ir"] as const;

export type TrustBadge = { name: string; linkUrl: string; imageUrl: string };

/** An https address on a known issuer's host (default port, no user info). */
export function isTrustBadgeUrl(value: unknown): value is string {
  if (typeof value !== "string" || value.length > 500) return false;
  try {
    const url = new URL(value);
    return url.protocol === "https:" && url.port === "" && url.username === "" && url.password === "" && (trustBadgeHosts as readonly string[]).includes(url.hostname);
  } catch {
    return false;
  }
}

/** The seals from the API, dropping any that are not on an issuer's host (at most six). */
export function toTrustBadges(value: readonly { name?: string | null; linkUrl?: string | null; imageUrl?: string | null }[] | null | undefined): TrustBadge[] {
  return (value ?? [])
    .filter((b) => typeof b.name === "string" && b.name.trim() !== "" && isTrustBadgeUrl(b.linkUrl) && isTrustBadgeUrl(b.imageUrl))
    .slice(0, 6)
    .map((b) => ({ name: b.name!.trim(), linkUrl: b.linkUrl!, imageUrl: b.imageUrl! }));
}
