// @vitest-environment jsdom
import { afterEach, describe, expect, it } from "vitest";
import { documentPath, grantConsent, initConsentMode, loadTags, revokeConsent, trackNavigation } from "./loader";
import { noTags } from "./tags";
import { itemsEvent, shopItem, trackEvent } from "./events";

type W = Parameters<typeof loadTags>[0];

const scripts = () => [...document.head.querySelectorAll("script")].map((s) => s.src);

afterEach(() => {
  document.head.innerHTML = "";
});

describe("tag loader", () => {
  it("starts Consent Mode denied where the shop asks, and updates it on the visitor's choice", () => {
    const w: W = {};
    initConsentMode(w, true);
    expect(Array.from(w.dataLayer![0] as ArrayLike<unknown>)).toEqual(["consent", "default", expect.objectContaining({ ad_storage: "denied", analytics_storage: "denied", ad_user_data: "denied", ad_personalization: "denied" })]);
    grantConsent(w);
    expect(Array.from(w.dataLayer![1] as ArrayLike<unknown>)).toEqual(["consent", "update", expect.objectContaining({ analytics_storage: "granted" })]);
    revokeConsent(w);
    expect(Array.from(w.dataLayer![2] as ArrayLike<unknown>)[2]).toMatchObject({ ad_storage: "denied" });

    const open: W = {};
    initConsentMode(open, false);
    expect(Array.from(open.dataLayer![0] as ArrayLike<unknown>)[2]).toMatchObject({ ad_storage: "granted" });
  });

  it("replays events fired before Consent Mode after its default", () => {
    const w: W = {};
    trackEvent(itemsEvent("view_item", "EUR", [shopItem({ number: 7, name: "Pot", price: 5 })]), w);
    expect(w.dataLayer).toBeUndefined();
    initConsentMode(w, true);
    const layer = w.dataLayer!;
    expect(Array.from(layer[0] as ArrayLike<unknown>)[1]).toBe("default");
    expect(layer.slice(1)).toEqual([{ ecommerce: null }, expect.objectContaining({ event: "view_item" })]);
    expect(w.__osPending).toEqual([]);
  });

  it("loads each tag once from its own host", () => {
    const w: W = {};
    initConsentMode(w, false);
    const tags = { ...noTags, gtmId: "GTM-AB12CD", ga4Id: "G-XYZ1234", metaPixelId: "1234567", matomoUrl: "https://stats.shop.test/", matomoSiteId: "2" };
    loadTags(w, document, tags);
    loadTags(w, document, tags);
    expect(scripts()).toEqual([
      "https://www.googletagmanager.com/gtm.js?id=GTM-AB12CD",
      "https://connect.facebook.net/en_US/fbevents.js",
      "https://stats.shop.test/matomo.js",
    ]);
    // GA4 runs inside GTM here, not on its own.
    expect(w.__osGa4Direct).toBeUndefined();
    expect(w._paq).toContainEqual(["setSiteId", "2"]);
    const pixel = w.fbq as unknown as { queue: unknown[][] };
    expect(pixel.queue).toEqual([["consent", "grant"], ["init", "1234567"], ["track", "PageView"]]);

    trackNavigation(w, document, "https://shop.test/fa/c/lamps");
    expect(pixel.queue.at(-1)).toEqual(["track", "PageView"]);
    expect(w._paq!.at(-1)).toEqual(["trackPageView"]);
  });

  it("loads GA4 on its own without a container", () => {
    const w: W = {};
    initConsentMode(w, false);
    loadTags(w, document, { ...noTags, ga4Id: "G-XYZ1234" });
    expect(scripts()).toEqual(["https://www.googletagmanager.com/gtag/js?id=G-XYZ1234"]);
    expect(w.__osGa4Direct).toBe(true);
  });

  it("knows the address the document was loaded from", () => {
    const perf = (name?: string) => ({ getEntriesByType: () => (name ? [{ name }] : []) }) as unknown as Performance;
    expect(documentPath(perf("http://shop.test/fa/admin/orders"), { pathname: "/fa/account/login" })).toBe("/fa/admin/orders");
    expect(documentPath(perf(), { pathname: "/fa" })).toBe("/fa");
    expect(documentPath(undefined, { pathname: "/en" })).toBe("/en");
  });

  it("does nothing on navigation before the tags are loaded", () => {
    const w: W = { _paq: [] };
    trackNavigation(w, document, "https://shop.test/fa");
    expect(w._paq).toEqual([]);
  });
});
