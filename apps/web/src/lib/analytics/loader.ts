import { trackEvent, type AnalyticsWindow } from "./events";
import { ga4Direct, type MarketingTags } from "./tags";

type LoaderWindow = AnalyticsWindow & { __osTagsLoaded?: boolean; _fbq?: unknown };

const granted = { ad_storage: "granted", ad_user_data: "granted", ad_personalization: "granted", analytics_storage: "granted" } as const;
const denied = { ad_storage: "denied", ad_user_data: "denied", ad_personalization: "denied", analytics_storage: "denied" } as const;

/**
 * Google Consent Mode v2: the dataLayer and gtag() exist from the start with consent denied where the shop asks for it
 * (granted where it does not), so tags that load later know the visitor's choice.
 */
export function initConsentMode(w: LoaderWindow, required: boolean): void {
  if (w.__osConsentReady) return;
  w.dataLayer ??= [];
  const layer = w.dataLayer;
  // gtag must push the arguments object itself (that is how gtag.js reads its queue).
  w.gtag ??= function gtag() {
    // eslint-disable-next-line prefer-rest-params
    layer.push(arguments);
  };
  w.gtag("consent", "default", { ...(required ? denied : granted), wait_for_update: 500 });
  w.__osConsentReady = true;
  const pending = w.__osPending ?? [];
  w.__osPending = [];
  for (const e of pending) trackEvent(e, w);
}

/**
 * The address this document was loaded from (its CSP belongs to it), not where client navigation has gone since;
 * the current address where the browser keeps no navigation entry.
 */
export function documentPath(perf: Pick<Performance, "getEntriesByType"> | undefined = globalThis.performance, loc: Pick<Location, "pathname"> = location): string {
  const entry = perf?.getEntriesByType?.("navigation")[0];
  if (!entry?.name) return loc.pathname;
  try {
    return new URL(entry.name).pathname;
  } catch {
    return loc.pathname;
  }
}

/** The visitor agreed: tell the tags (Consent Mode update, Pixel and Matomo consent). */
export function grantConsent(w: LoaderWindow): void {
  w.gtag?.("consent", "update", granted);
  w.fbq?.("consent", "grant");
  w._paq?.push(["setConsentGiven"]);
}

/** The visitor took the consent back: loaded tags stop using cookies (they leave the page on the next load). */
export function revokeConsent(w: LoaderWindow): void {
  w.gtag?.("consent", "update", denied);
  w.fbq?.("consent", "revoke");
  w._paq?.push(["forgetConsentGiven"]);
}

function addScript(d: Document, src: string) {
  const script = d.createElement("script");
  script.async = true;
  script.src = src;
  d.head.appendChild(script);
}

/** Loads the shop's tags once (after consent where it is needed). */
export function loadTags(w: LoaderWindow, d: Document, tags: MarketingTags): void {
  if (w.__osTagsLoaded) return;
  w.__osTagsLoaded = true;
  w.dataLayer ??= [];

  if (tags.gtmId) {
    w.dataLayer.push({ "gtm.start": Date.now(), event: "gtm.js" });
    addScript(d, `https://www.googletagmanager.com/gtm.js?id=${encodeURIComponent(tags.gtmId)}`);
  } else if (ga4Direct(tags)) {
    w.__osGa4Direct = true;
    w.gtag?.("js", new Date());
    w.gtag?.("config", tags.ga4Id);
    addScript(d, `https://www.googletagmanager.com/gtag/js?id=${encodeURIComponent(tags.ga4Id!)}`);
  }

  if (tags.metaPixelId) {
    // What Meta's snippet sets up: calls wait in the queue until fbevents.js arrives and sets callMethod.
    type Pixel = ((...args: unknown[]) => void) & { callMethod?: (...args: unknown[]) => void; queue: unknown[][]; push: unknown; loaded: boolean; version: string };
    const fbq = function (...args: unknown[]) {
      if (fbq.callMethod) fbq.callMethod(...args);
      else fbq.queue.push(args);
    } as Pixel;
    fbq.queue = [];
    fbq.push = fbq;
    fbq.loaded = true;
    fbq.version = "2.0";
    w.fbq = fbq;
    w._fbq = fbq;
    fbq("consent", "grant");
    fbq("init", tags.metaPixelId);
    fbq("track", "PageView");
    addScript(d, "https://connect.facebook.net/en_US/fbevents.js");
  }

  if (tags.matomoUrl && tags.matomoSiteId) {
    w._paq ??= [];
    w._paq.push(["setTrackerUrl", `${tags.matomoUrl}matomo.php`], ["setSiteId", tags.matomoSiteId], ["setConsentGiven"], ["enableLinkTracking"], ["trackPageView"]);
    addScript(d, `${tags.matomoUrl}matomo.js`);
  }
}

/** A navigation inside the shop (no full page load): the tags that do not see it on their own count a page view. */
export function trackNavigation(w: LoaderWindow, d: Document, url: string): void {
  if (!w.__osTagsLoaded) return;
  w.fbq?.("track", "PageView");
  w._paq?.push(["setCustomUrl", url], ["setDocumentTitle", d.title], ["trackPageView"]);
}
