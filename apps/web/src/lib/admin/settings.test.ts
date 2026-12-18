import { describe, expect, it } from "vitest";
import { badgeFromSnippet, badgesRequest, gatewayField, loginField, runtimeTimeZones, settingsRequest, timeZoneChoices, type StoreSettingsAdmin } from "./settings";

const view: StoreSettingsAdmin = {
  name: null,
  configuredName: "Shop",
  contactEmail: null,
  contactPhone: null,
  address: null,
  timeZone: null,
  emailSignUp: { on: true, available: true },
  phoneSignUp: { on: true, available: false },
  guestCheckout: { on: true, available: true },
  sms: { on: false, available: false },
  logins: [{ key: "google", name: "google", on: true }],
  gateways: [
    { key: "zarinpal", name: "ZarinPal", on: true },
    { key: "mellat", name: "Mellat", on: true },
  ],
  cookieConsent: false,
  orderAlerts: true,
};

describe("trust seals", () => {
  it("trims the rows and drops empty ones", () => {
    expect(badgesRequest([{ name: " eNamad ", linkUrl: " https://a ", imageUrl: "https://b" }, { name: " ", linkUrl: "", imageUrl: "" }])).toEqual({
      badges: [{ name: "eNamad", linkUrl: "https://a", imageUrl: "https://b" }],
    });
  });

  it("reads both addresses from the issuer's HTML snippet", () => {
    const snippet = `<a referrerpolicy='origin' target='_blank' href='https://trustseal.enamad.ir/?id=1&amp;Code=x'><img referrerpolicy='origin' src='https://trustseal.enamad.ir/logo.aspx?id=1&amp;Code=x' alt='' style='cursor:pointer' code='x'></a>`;
    expect(badgeFromSnippet(snippet)).toEqual({ linkUrl: "https://trustseal.enamad.ir/?id=1&Code=x", imageUrl: "https://trustseal.enamad.ir/logo.aspx?id=1&Code=x" });
    expect(badgeFromSnippet("https://trustseal.enamad.ir/?id=1")).toBeNull();
  });
});

describe("store settings form", () => {
  it("sends the texts as typed and the switches that are off", () => {
    const form = new FormData();
    form.set("name", " My Shop ");
    form.set("contactEmail", "");
    form.set("timeZone", "Asia/Tehran");
    form.set("guestCheckout", "on");
    form.set(gatewayField("mellat"), "on");

    expect(settingsRequest(form, view)).toEqual({
      name: " My Shop ",
      contactEmail: "",
      contactPhone: null,
      address: null,
      timeZone: "Asia/Tehran",
      emailSignUp: false,
      // Not offered by the deployment: the saved values stay.
      phoneSignUp: true,
      guestCheckout: true,
      sms: false,
      loginsOff: ["google"],
      gatewaysOff: ["zarinpal"],
      cookieConsent: false,
      orderAlerts: false,
    });
    form.set("cookieConsent", "on");
    expect(settingsRequest(form, view).cookieConsent).toBe(true);
    form.set("orderAlerts", "on");
    expect(settingsRequest(form, view).orderAlerts).toBe(true);
    form.set(loginField("google"), "on");
    expect(settingsRequest(form, view).loginsOff).toEqual([]);
  });

  it("lists time zones in order and keeps the saved one", () => {
    expect(timeZoneChoices(["Europe/Berlin", "UTC", "Asia/Tehran", "Asia/Tehran"], null)).toEqual(["Asia/Tehran", "Europe/Berlin"]);
    expect(timeZoneChoices(["Europe/Berlin"], "Asia/Yerevan")).toEqual(["Asia/Yerevan", "Europe/Berlin"]);
    expect(runtimeTimeZones()).toContain("Asia/Tehran");
  });
});
