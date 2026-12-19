/**
 * The shop's own page counter (API PageViewService): one small POST per page, without cookies or storage. The first
 * page of the browser tab's visit (a full load) is the landing page and carries the referrer; navigations inside the
 * shop do not. Personal pages are not reported.
 */
const personal = /^\/[a-z]{2}\/(account|admin|order)(\/|$)/;

/** True for a storefront page under a locale that is not personal (account, admin, order pages are never counted). */
export function shouldCount(path: string): boolean {
  return /^\/[a-z]{2}(\/|$)/.test(path) && !personal.test(path);
}

/** The POST body for one view; only the landing page sends the referrer. */
export function pageViewBody(path: string, referrer: string, landing: boolean): { path: string; referrer: string | null; landing: boolean } {
  return { path, referrer: landing && referrer ? referrer : null, landing };
}

/** Sends the view; a failure only loses the count. */
export function sendPageView(path: string, referrer: string, landing: boolean, fetchImpl: typeof fetch = fetch): void {
  if (!shouldCount(path)) return;
  fetchImpl("/api/v1/analytics/views", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(pageViewBody(path, referrer, landing)),
    keepalive: true,
  }).catch(() => undefined);
}

/** Reports a "not found" page for the 404 report (the API keeps the address and only the referring site). */
export function sendNotFound(path: string, referrer: string, fetchImpl: typeof fetch = fetch): void {
  fetchImpl("/api/v1/analytics/not-found", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ path, referrer: referrer || null }),
    keepalive: true,
  }).catch(() => undefined);
}
