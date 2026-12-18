/**
 * Where a buyer came from: the campaign (utm_*) or the referring site of a visit, kept in the browser (localStorage
 * os_source) only where optional tags are allowed, and sent with the order. First touch = the first visit kept, last
 * touch = the last visit that came from a campaign or another site (a direct visit does not replace it). The API
 * cleans and classifies it; nothing here identifies the visitor.
 */

export type Touch = { source: string | null; medium: string | null; campaign: string | null; referrer: string | null };

export type Attribution = { first: Touch | null; last: Touch | null };

type Stored = { first: Touch | null; firstAt: number; last: Touch | null; lastAt: number };

/** localStorage key of the stored first and last touch. */
export const attributionKey = "os_source";

/** Touches older than this are forgotten (a common attribution window). */
export const attributionDays = 90;

const dayMs = 24 * 60 * 60 * 1000;

const clip = (value: string | null) => (value ? value.trim().slice(0, 100) || null : null);

/** The referring host (no path or query: those may hold someone's search), or null for none or the shop itself. */
export function referrerHost(referrer: string, shopHost: string): string | null {
  try {
    const url = new URL(referrer);
    if (url.protocol !== "https:" && url.protocol !== "http:") return null;
    const host = url.hostname.toLowerCase().replace(/^www\./, "");
    // The shop itself, with or without a port, is not a referrer.
    return host === shopHost.toLowerCase().replace(/:\d+$/, "").replace(/^www\./, "") ? null : host;
  } catch {
    return null;
  }
}

/** The touch of a landing page; null for a direct visit (no campaign, no other site). Ad click ids count as a campaign. */
export function touchFrom(url: URL, referrer: string, shopHost: string): Touch | null {
  const q = url.searchParams;
  let source = clip(q.get("utm_source"));
  let medium = clip(q.get("utm_medium"));
  const campaign = clip(q.get("utm_campaign"));
  if (!source && !medium && q.get("gclid")) [source, medium] = ["google", "cpc"];
  if (!source && !medium && q.get("fbclid")) [source, medium] = ["facebook", "social"];
  const host = referrerHost(referrer, shopHost);
  if (!source && !medium && !campaign && !host) return null;
  return { source, medium, campaign, referrer: host };
}

function read(storage: Storage, now: number): Stored | null {
  try {
    const value = JSON.parse(storage.getItem(attributionKey) ?? "null") as Stored | null;
    if (!value || typeof value.firstAt !== "number" || typeof value.lastAt !== "number") return null;
    return now - value.lastAt > attributionDays * dayMs ? null : value;
  } catch {
    return null;
  }
}

/** Keeps a landing's touch: the first one stays, a non-direct one becomes the last. */
export function rememberTouch(touch: Touch | null, storage: Storage, now = Date.now()): void {
  const stored = read(storage, now);
  const next: Stored = !stored
    ? { first: touch, firstAt: now, last: touch, lastAt: now }
    : touch
      ? { ...stored, last: touch, lastAt: now }
      : stored;
  try {
    storage.setItem(attributionKey, JSON.stringify(next));
  } catch {
    // Storage full or blocked: the order is then of unknown origin.
  }
}

/** What goes with the order; null when nothing was kept (the order's origin is then unknown). */
export function readAttribution(storage: Storage | null | undefined, now = Date.now()): Attribution | null {
  if (!storage) return null;
  const stored = read(storage, now);
  if (!stored) return null;
  const first = now - stored.firstAt > attributionDays * dayMs ? null : stored.first;
  return { first, last: stored.last };
}

/** Drops the stored touches (the visitor withdrew consent); storage errors are ignored. */
export function forgetAttribution(storage: Storage): void {
  try {
    storage.removeItem(attributionKey);
  } catch {
    // Nothing to do.
  }
}

/** localStorage when the browser lets us use it. */
export function browserStorage(): Storage | null {
  try {
    return typeof window === "undefined" ? null : window.localStorage;
  } catch {
    return null;
  }
}
