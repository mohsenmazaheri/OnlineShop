import { describe, expect, it } from "vitest";
import { gatewayField, loginField, runtimeTimeZones, settingsRequest, timeZoneChoices, type StoreSettingsAdmin } from "./settings";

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
};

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
    });
    form.set(loginField("google"), "on");
    expect(settingsRequest(form, view).loginsOff).toEqual([]);
  });

  it("lists time zones in order and keeps the saved one", () => {
    expect(timeZoneChoices(["Europe/Berlin", "UTC", "Asia/Tehran", "Asia/Tehran"], null)).toEqual(["Asia/Tehran", "Europe/Berlin"]);
    expect(timeZoneChoices(["Europe/Berlin"], "Asia/Yerevan")).toEqual(["Asia/Yerevan", "Europe/Berlin"]);
    expect(runtimeTimeZones()).toContain("Asia/Tehran");
  });
});
