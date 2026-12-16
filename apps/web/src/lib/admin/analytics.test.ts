import { describe, expect, it } from "vitest";
import { analyticsQuery, channelQuery, pageHref, pageLabel, redirectHref, searchQuery, share, tagsRequest, visitBars } from "./analytics";

describe("analytics admin helpers", () => {
  it("passes on only real dates", () => {
    expect(analyticsQuery("2026-03-01", "2026-03-31")).toBe("?from=2026-03-01&to=2026-03-31");
    expect(analyticsQuery("x", ["2026-03-01"])).toBe("");
  });

  it("names and links counted pages", () => {
    expect(pageLabel("/", null, "Home")).toBe("Home");
    expect(pageLabel("p/1006", "Lamp", "Home")).toBe("Lamp");
    expect(pageLabel("c/lamps", null, "Home")).toBe("/c/lamps");
    expect(pageHref("fa", "/")).toBe("/fa");
    expect(pageHref("fa", "p/1006")).toBe("/fa/p/1006");
  });

  it("draws the visits as bars", () => {
    const { bars, top } = visitBars([{ day: "2026-03-01", views: 9, visits: 4, orders: 1, sales: 0 }, { day: "2026-03-02", views: 0, visits: 0, orders: 0, sales: 0 }], 100, 50);
    expect(top).toBe(5);
    expect(bars.map((b) => [b.date, b.height])).toEqual([["2026-03-01", 40], ["2026-03-02", 0]]);
  });

  it("sends the tags as typed, empty as null", () => {
    const form = new FormData();
    form.set("gtmId", " gtm-ab12cd ");
    form.set("ga4Id", "");
    expect(tagsRequest(form)).toEqual({ gtmId: "gtm-ab12cd", ga4Id: null, metaPixelId: null, matomoUrl: null, matomoSiteId: null });
  });

  it("builds the marketing reports' queries and links", () => {
    expect(channelQuery("2026-03-01", null, "first")).toBe("?from=2026-03-01&firstTouch=true");
    expect(channelQuery(null, null, "first")).toBe("?firstTouch=true");
    expect(channelQuery(null, null, "last")).toBe("");
    expect(searchQuery("en", ["fa", "en"])).toBe("?locale=en");
    expect(searchQuery("xx", ["fa", "en"])).toBe("");
    expect(redirectHref("fa", "/fa/p/9/old")).toBe("/fa/admin/seo?from=%2Ffa%2Fp%2F9%2Fold#redirects");
    expect([share(25, 100), share(5, 0), share(150, 100)]).toEqual([0.25, 0, 1]);
  });
});
