import { describe, expect, it } from "vitest";
import { defaultBranding, fallbackStore, isTimeZone, telHref, toContact, toStoreSettings } from "./settings";

describe("store settings from the API", () => {
  it("keeps valid API settings", () => {
    expect(
      toStoreSettings({
        name: " Shop ",
        defaultLocale: "en",
        locales: ["fa", "en"],
        currency: "EUR",
        signUp: { email: true, phone: true },
        signIn: { password: true, phoneCode: true, external: ["google"] },
        checkout: { guest: true, shippingCountries: ["IR"] },
      }),
    ).toEqual({
      name: "Shop",
      defaultLocale: "en",
      locales: ["fa", "en"],
      currency: "EUR",
      signUp: { email: true, phone: true },
      signIn: { password: true, phoneCode: true, external: ["google"] },
      checkout: { guest: true, shippingCountries: ["IR"] },
      branding: defaultBranding,
      contact: { email: null, phone: null, address: null },
      timeZone: null,
      cookieConsent: false,
      trustBadges: [],
      tags: { gtmId: null, ga4Id: null, metaPixelId: null, matomoUrl: null, matomoSiteId: null },
      verification: { google: null, bing: null },
      features: [],
    });
  });

  it("takes well-formed site verification codes", () => {
    const store = toStoreSettings({ name: "S", locales: ["fa"], verification: { google: "Ab_12-cdEFgh34", bing: "<bad>" } });
    expect(store.verification).toEqual({ google: "Ab_12-cdEFgh34", bing: null });
  });

  it("takes the cookie banner switch and only valid trust seals", () => {
    const seal = { name: "eNamad", linkUrl: "https://trustseal.enamad.ir/?id=1", imageUrl: "https://trustseal.enamad.ir/logo.aspx?id=1" };
    const store = toStoreSettings({ name: "S", locales: ["fa"], defaultLocale: "fa", cookieConsent: true, trustBadges: [seal, { ...seal, imageUrl: "https://x.test/a.png" }] });
    expect(store.cookieConsent).toBe(true);
    expect(store.trustBadges).toEqual([seal]);
  });

  it("drops locales this web build cannot render, and repeats", () => {
    expect(toStoreSettings({ name: "S", defaultLocale: "fa", locales: ["fa", "xx", "fa", "de"] }).locales).toEqual(["fa", "de"]);
  });

  it("moves the default locale to the first offered one when it is not offered", () => {
    expect(toStoreSettings({ name: "S", defaultLocale: "ar", locales: ["hy", "en"] }).defaultLocale).toBe("hy");
  });

  it("assumes email sign-up only when the API does not say", () => {
    const settings = toStoreSettings({ name: "S", locales: ["en"] });
    expect(settings.signUp).toEqual({ email: true, phone: false });
    expect(settings.signIn).toEqual({ password: true, phoneCode: false, external: [] });
  });

  it("falls back when the API is unreachable or returns nothing usable", () => {
    expect(toStoreSettings(null)).toEqual(fallbackStore);
    expect(toStoreSettings({ name: "Mine", locales: ["xx"] })).toEqual({ ...fallbackStore, name: "Mine" });
    expect(toStoreSettings({ name: "  ", locales: ["en"] }).name).toBe(fallbackStore.name);
  });
});

describe("external providers from the API", () => {
  it("keeps only providers this web build has buttons for", () => {
    const settings = toStoreSettings({ name: "S", locales: ["en"], signIn: { external: ["google", "myspace", "microsoft"] } });

    expect(settings.signIn.external).toEqual(["google", "microsoft"]);
  });

  it("offers none when the API says nothing", () => {
    expect(toStoreSettings({ name: "S", locales: ["en"] }).signIn.external).toEqual([]);
  });
});

describe("checkout settings from the API", () => {
  it("keeps guest checkout and valid country codes", () => {
    const settings = toStoreSettings({ name: "S", locales: ["en"], checkout: { guest: false, shippingCountries: ["AM", "de", "DE", "AM"] } });

    expect(settings.checkout).toEqual({ guest: false, shippingCountries: ["AM", "DE"] });
  });

  it("defaults to guest checkout on and no countries", () => {
    expect(toStoreSettings({ name: "S", locales: ["en"] }).checkout).toEqual({ guest: true, shippingCountries: [] });
  });
});

describe("currency from the API", () => {
  it("keeps a valid ISO code and falls back to IRR otherwise", () => {
    expect(toStoreSettings({ name: "S", locales: ["en"], currency: "AMD" }).currency).toBe("AMD");
    expect(toStoreSettings({ name: "S", locales: ["en"], currency: "euro" }).currency).toBe("IRR");
    expect(toStoreSettings({ name: "S", locales: ["en"] }).currency).toBe("IRR");
  });
});

describe("contact details and time zone from the API", () => {
  it("keeps what links can safely use and drops the rest", () => {
    expect(toContact({ email: " shop@example.com ", phone: "+98 21 1234-5678", address: " Tehran " })).toEqual({
      email: "shop@example.com",
      phone: "+98 21 1234-5678",
      address: "Tehran",
    });
    expect(toContact({ email: "javascript:alert(1)", phone: "call us", address: "  " })).toEqual({ email: null, phone: null, address: null });
    expect(toContact(null)).toEqual({ email: null, phone: null, address: null });
    expect(telHref("+98 (21) 1234-5678")).toBe("tel:+982112345678");
  });

  it("knows real time zones only", () => {
    expect(isTimeZone("Asia/Tehran")).toBe(true);
    expect(isTimeZone("Mars/Olympus")).toBe(false);
    expect(isTimeZone(null)).toBe(false);
    expect(toStoreSettings({ name: "S", locales: ["fa"], defaultLocale: "fa", timeZone: "Asia/Yerevan" }).timeZone).toBe("Asia/Yerevan");
    expect(toStoreSettings({ name: "S", locales: ["fa"], defaultLocale: "fa", timeZone: "nowhere" }).timeZone).toBeNull();
  });
});
