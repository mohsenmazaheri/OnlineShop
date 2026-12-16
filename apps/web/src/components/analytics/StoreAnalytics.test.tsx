// @vitest-environment jsdom
import { act, cleanup, render } from "@testing-library/react";
import { StrictMode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { noTags } from "@/lib/analytics/tags";
import { saveConsent } from "@/components/consent/CookieBanner";

const { nav } = vi.hoisted(() => ({ nav: { pathname: "/fa" } }));
vi.mock("next/navigation", () => ({ usePathname: () => nav.pathname }));

import { StoreAnalytics } from "./StoreAnalytics";
import { TrackEvent } from "./TrackEvent";

const fetchMock = vi.fn();
const tags = { ...noTags, metaPixelId: "1234567" };
type W = Window & { dataLayer?: unknown[]; gtag?: unknown; fbq?: unknown; _fbq?: unknown; __osTagsLoaded?: boolean; __osConsentReady?: boolean; __osPending?: unknown[] };

function reset() {
  const w = window as W;
  delete w.dataLayer;
  delete w.gtag;
  delete w.fbq;
  delete w._fbq;
  delete w.__osTagsLoaded;
  delete w.__osConsentReady;
  delete w.__osPending;
  document.head.innerHTML = "";
  document.cookie = "os_consent=; Path=/; Max-Age=0";
  window.localStorage.clear();
}

beforeEach(() => {
  reset();
  nav.pathname = "/fa";
  fetchMock.mockReset().mockResolvedValue(new Response(null, { status: 204 }));
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  reset();
});

const pixelLoaded = () => document.head.querySelector('script[src="https://connect.facebook.net/en_US/fbevents.js"]') !== null;

describe("StoreAnalytics", () => {
  it("counts the landing page and later navigations", () => {
    const { rerender } = render(<StoreAnalytics tags={noTags} consentRequired={false} />);
    nav.pathname = "/fa/c/lamps";
    rerender(<StoreAnalytics tags={noTags} consentRequired={false} />);

    const bodies = fetchMock.mock.calls.map((c) => JSON.parse((c[1] as RequestInit).body as string));
    expect(bodies).toEqual([
      { path: "/fa", referrer: null, landing: true },
      { path: "/fa/c/lamps", referrer: null, landing: false },
    ]);
  });

  it("loads the tags at once where the shop does not ask for consent", () => {
    render(<StoreAnalytics tags={tags} consentRequired={false} />);
    expect(pixelLoaded()).toBe(true);
  });

  it("waits for 'accept all' where the shop asks, with Consent Mode denied until then", () => {
    render(<StoreAnalytics tags={tags} consentRequired />);
    expect(pixelLoaded()).toBe(false);
    expect(Array.from((window as W).dataLayer![0] as ArrayLike<unknown>)[2]).toMatchObject({ analytics_storage: "denied" });

    act(() => saveConsent("necessary"));
    expect(pixelLoaded()).toBe(false);

    act(() => saveConsent("all"));
    expect(pixelLoaded()).toBe(true);
  });
});

describe("StoreAnalytics and the order's origin", () => {
  afterEach(() => {
    window.localStorage.clear();
    window.history.replaceState({}, "", "/");
  });

  it("keeps the landing campaign only once optional storage is allowed, and forgets it when refused", () => {
    window.history.replaceState({}, "", "/fa?utm_source=news&utm_medium=email");
    render(<StoreAnalytics tags={noTags} consentRequired />);
    expect(window.localStorage.getItem("os_source")).toBeNull();

    act(() => saveConsent("all"));
    expect(JSON.parse(window.localStorage.getItem("os_source")!).last).toMatchObject({ source: "news", medium: "email" });

    act(() => saveConsent("necessary"));
    expect(window.localStorage.getItem("os_source")).toBeNull();
  });

  it("keeps it at once where the shop does not ask", () => {
    window.history.replaceState({}, "", "/fa?gclid=x");
    render(<StoreAnalytics tags={noTags} consentRequired={false} />);
    expect(JSON.parse(window.localStorage.getItem("os_source")!).first).toMatchObject({ source: "google", medium: "cpc" });
  });
});

describe("StoreAnalytics outside the shop", () => {
  it("never loads tags in the admin panel, and tells Consent Mode only once", () => {
    nav.pathname = "/fa/admin";
    const { rerender } = render(<StoreAnalytics tags={tags} consentRequired={false} />);
    expect(pixelLoaded()).toBe(false);

    nav.pathname = "/fa";
    rerender(<StoreAnalytics tags={tags} consentRequired={false} />);
    nav.pathname = "/fa/c/lamps";
    rerender(<StoreAnalytics tags={tags} consentRequired={false} />);
    expect(pixelLoaded()).toBe(true);
    const updates = ((window as W).dataLayer ?? []).filter((e) => Array.from(e as ArrayLike<unknown>)[1] === "update");
    expect(updates).toHaveLength(1);
  });
});

describe("TrackEvent", () => {
  beforeEach(() => {
    (window as W).__osConsentReady = true;
  });

  it("records the event once", () => {
    const event = { event: "view_item" as const, ecommerce: { currency: "EUR", value: 5, items: [{ item_id: "1", item_name: "Pot", price: 5, quantity: 1 }] } };
    const { rerender } = render(<TrackEvent event={event} />);
    rerender(<TrackEvent event={event} />);
    expect((window as W).dataLayer).toEqual([{ ecommerce: null }, event]);
  });

  it("records once under StrictMode, and again for the next page", () => {
    const event = { event: "view_item" as const, ecommerce: { currency: "EUR", value: 5, items: [{ item_id: "2", item_name: "Cup", price: 5, quantity: 1 }] } };
    const { rerender } = render(
      <StrictMode>
        <TrackEvent event={event} />
      </StrictMode>,
    );
    const next = { ...event, ecommerce: { ...event.ecommerce, items: [{ ...event.ecommerce.items[0], item_id: "3" }] } };
    rerender(
      <StrictMode>
        <TrackEvent event={next} />
      </StrictMode>,
    );
    expect((window as W).dataLayer).toEqual([{ ecommerce: null }, event, { ecommerce: null }, next]);
  });
});
