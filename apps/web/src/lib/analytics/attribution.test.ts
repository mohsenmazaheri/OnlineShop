import { describe, expect, it } from "vitest";
import { attributionDays, attributionKey, forgetAttribution, readAttribution, referrerHost, rememberTouch, touchFrom } from "./attribution";

/** A Storage in memory. */
function memory(): Storage {
  const data = new Map<string, string>();
  return {
    get length() {
      return data.size;
    },
    clear: () => data.clear(),
    getItem: (k) => data.get(k) ?? null,
    key: (i) => [...data.keys()][i] ?? null,
    removeItem: (k) => void data.delete(k),
    setItem: (k, v) => void data.set(k, v),
  };
}

const day = 24 * 60 * 60 * 1000;

describe("attribution", () => {
  it("reads the campaign and only the referring host", () => {
    expect(touchFrom(new URL("https://shop.test/fa?utm_source=News&utm_medium=email&utm_campaign=May"), "", "shop.test")).toEqual({
      source: "News",
      medium: "email",
      campaign: "May",
      referrer: null,
    });
    expect(touchFrom(new URL("https://shop.test/fa"), "https://www.google.com/search?q=private", "shop.test")).toEqual({
      source: null,
      medium: null,
      campaign: null,
      referrer: "google.com",
    });
    expect(touchFrom(new URL("https://shop.test/fa?gclid=abc"), "", "shop.test")).toMatchObject({ source: "google", medium: "cpc" });
    expect(touchFrom(new URL("https://shop.test/fa?fbclid=abc"), "", "shop.test")).toMatchObject({ source: "facebook", medium: "social" });
    // Direct, or coming from the shop itself.
    expect(touchFrom(new URL("https://shop.test/fa"), "", "shop.test")).toBeNull();
    expect(touchFrom(new URL("https://shop.test/fa"), "https://www.shop.test/fa/c/x", "shop.test")).toBeNull();
    expect(referrerHost("android-app://x", "shop.test")).toBeNull();
    expect(referrerHost("http://localhost:3000/fa", "localhost:3000")).toBeNull();
  });

  it("keeps the first touch and replaces the last only with a non-direct one", () => {
    const storage = memory();
    const google = { source: null, medium: null, campaign: null, referrer: "google.com" };
    const news = { source: "news", medium: "email", campaign: null, referrer: null };
    rememberTouch(google, storage, 0);
    rememberTouch(null, storage, day);
    expect(readAttribution(storage, day)).toEqual({ first: google, last: google });
    rememberTouch(news, storage, 2 * day);
    expect(readAttribution(storage, 2 * day)).toEqual({ first: google, last: news });
  });

  it("remembers a direct first visit, forgets old touches and on request", () => {
    const storage = memory();
    rememberTouch(null, storage, 0);
    expect(readAttribution(storage, 1)).toEqual({ first: null, last: null });
    expect(readAttribution(storage, (attributionDays + 1) * day)).toBeNull();

    const news = { source: "news", medium: "email", campaign: null, referrer: null };
    rememberTouch(news, storage, (attributionDays + 1) * day);
    expect(readAttribution(storage, (attributionDays + 1) * day)).toEqual({ first: news, last: news });
    forgetAttribution(storage);
    expect(storage.getItem(attributionKey)).toBeNull();
    expect(readAttribution(null)).toBeNull();

    storage.setItem(attributionKey, "{broken");
    expect(readAttribution(storage)).toBeNull();
  });
});
