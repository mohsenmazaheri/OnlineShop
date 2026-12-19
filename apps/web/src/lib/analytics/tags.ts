/**
 * The shop's marketing tags from /store (API MarketingTags): ids only, checked here again before any of them goes into
 * a script address or the CSP. Loaded in the browser only when optional tags are allowed (lib/consent/consent.ts).
 */
export type MarketingTags = {
  gtmId: string | null;
  ga4Id: string | null;
  metaPixelId: string | null;
  matomoUrl: string | null;
  matomoSiteId: string | null;
};

/** No marketing tags (the API is unreachable or the shop set none). */
export const noTags: MarketingTags = { gtmId: null, ga4Id: null, metaPixelId: null, matomoUrl: null, matomoSiteId: null };

type TagsLike = { [K in keyof MarketingTags]?: string | null } | null | undefined;

const pick = (value: string | null | undefined, pattern: RegExp) => (typeof value === "string" && pattern.test(value) ? value : null);

/** An https Matomo address without query, user or port, ending in "/" (the same rule as the API). */
export function isMatomoUrl(value: unknown): value is string {
  if (typeof value !== "string" || value.length > 200 || !value.endsWith("/")) return false;
  try {
    const url = new URL(value);
    return url.protocol === "https:" && url.port === "" && url.username === "" && url.password === "" && url.search === "" && url.hash === "";
  } catch {
    return false;
  }
}

/** The tags from the API, each dropped when it does not look like its kind of id. */
export function toMarketingTags(value: TagsLike): MarketingTags {
  const matomoUrl = isMatomoUrl(value?.matomoUrl) ? value!.matomoUrl! : null;
  const matomoSiteId = pick(value?.matomoSiteId, /^[0-9]{1,6}$/);
  return {
    gtmId: pick(value?.gtmId, /^GTM-[A-Z0-9]{4,12}$/),
    ga4Id: pick(value?.ga4Id, /^G-[A-Z0-9]{4,15}$/),
    metaPixelId: pick(value?.metaPixelId, /^[0-9]{6,20}$/),
    matomoUrl: matomoUrl && matomoSiteId ? matomoUrl : null,
    matomoSiteId: matomoUrl && matomoSiteId ? matomoSiteId : null,
  };
}

/** True when at least one tag is set (nothing to load otherwise). */
export function hasTags(tags: MarketingTags): boolean {
  return Boolean(tags.gtmId || tags.ga4Id || tags.metaPixelId || tags.matomoUrl);
}

/** GA4 is loaded on its own only without a GTM container (the container then carries GA4 itself). */
export function ga4Direct(tags: MarketingTags): boolean {
  return Boolean(tags.ga4Id && !tags.gtmId);
}

const google = {
  script: ["https://www.googletagmanager.com"],
  connect: ["https://www.googletagmanager.com", "https://*.google-analytics.com", "https://*.analytics.google.com"],
  img: ["https://www.googletagmanager.com", "https://*.google-analytics.com"],
};

/** The hosts the CSP must allow for the tags that are set (nothing when none is). */
/** The admin panel runs no third-party tags: nothing outside the shop's own code next to a staff session. */
export function tagsAllowedOn(path: string): boolean {
  return !/^\/[a-z]{2}\/admin(\/|$)/.test(path);
}

/** The hosts the set tags load from, per CSP directive, so the proxy widens the CSP by exactly these. */
export function tagSources(tags: MarketingTags): { script: string[]; connect: string[]; img: string[] } {
  const script = new Set<string>();
  const connect = new Set<string>();
  const img = new Set<string>();
  const add = (s: { script: string[]; connect: string[]; img: string[] }) => {
    s.script.forEach((h) => script.add(h));
    s.connect.forEach((h) => connect.add(h));
    s.img.forEach((h) => img.add(h));
  };
  if (tags.gtmId || tags.ga4Id) add(google);
  if (tags.metaPixelId) add({ script: ["https://connect.facebook.net"], connect: ["https://www.facebook.com", "https://connect.facebook.net"], img: ["https://www.facebook.com"] });
  if (tags.matomoUrl) {
    const origin = new URL(tags.matomoUrl).origin;
    add({ script: [origin], connect: [origin], img: [origin] });
  }
  return { script: [...script], connect: [...connect], img: [...img] };
}
