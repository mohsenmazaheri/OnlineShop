// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import type { AnalyticsReport } from "@/lib/admin/analytics";
import { noTags } from "@/lib/analytics/tags";
import { formatMoney } from "@/lib/i18n/format-money";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { AnalyticsReportView } from "./AnalyticsReport";
import { MarketingTagsForm } from "./MarketingTagsForm";

const texts = en.admin;
const fetchMock = vi.fn();

beforeEach(() => {
  fetchMock.mockReset();
  router.refresh.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const report: AnalyticsReport = {
  from: "2026-03-01",
  to: "2026-03-02",
  currency: "EUR",
  days: [
    { day: "2026-03-01", views: 30, visits: 10, orders: 2, sales: 50 },
    { day: "2026-03-02", views: 0, visits: 0, orders: 0, sales: 0 },
  ],
  views: 30,
  visits: 10,
  orders: 2,
  sales: 50,
  conversion: 0.2,
  pages: [
    { target: "p/1006", title: "Lamp", views: 20, visits: 3 },
    { target: "/", title: null, views: 10, visits: 7 },
  ],
  referrers: [{ target: "google.com", title: null, views: 6, visits: 6 }],
};

describe("AnalyticsReportView", () => {
  it("shows the totals, the most viewed pages and the referring sites", () => {
    render(<AnalyticsReportView locale="en" texts={texts} report={report} />);

    expect(screen.getByText("20%")).toBeTruthy();
    expect(screen.getByText(formatMoney(50, "EUR", "en"))).toBeTruthy();
    expect(screen.getByRole("link", { name: "Lamp" }).getAttribute("href")).toBe("/en/p/1006");
    expect(screen.getByRole("link", { name: texts.analyticsHome }).getAttribute("href")).toBe("/en");
    expect(screen.getByText("google.com")).toBeTruthy();
    // A table for screen readers next to the chart.
    expect(within(screen.getByRole("table", { name: texts.analyticsChart })).getAllByRole("row")).toHaveLength(2);
  });

  it("shows a dash without visits", () => {
    render(<AnalyticsReportView locale="en" texts={texts} report={{ ...report, conversion: null, pages: [], referrers: [] }} />);
    expect(screen.getByText("—")).toBeTruthy();
    expect(screen.getAllByText(texts.analyticsEmpty)).toHaveLength(2);
  });
});

describe("MarketingTagsForm", () => {
  it("saves the ids and refreshes the storefront", async () => {
    fetchMock.mockImplementation(async (url: string) => (url.startsWith("/api/") ? new Response(JSON.stringify(noTags), { status: 200 }) : new Response(null, { status: 204 })));
    render(<MarketingTagsForm locale="en" texts={texts} tags={{ ...noTags, metaPixelId: "1234567" }} />);

    expect((screen.getByLabelText(texts.settingsTagPixel) as HTMLInputElement).value).toBe("1234567");
    fireEvent.change(screen.getByLabelText(texts.settingsTagGtm), { target: { value: "GTM-AB12CD" } });
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);

    await waitFor(() => expect(screen.getByText(texts.saved)).toBeTruthy());
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, init.method]).toEqual(["/api/v1/admin/settings/tags", "PUT"]);
    expect(JSON.parse(init.body as string)).toEqual({ gtmId: "GTM-AB12CD", ga4Id: null, metaPixelId: "1234567", matomoUrl: null, matomoSiteId: null });
    expect(router.refresh).toHaveBeenCalled();
  });

  it("shows the API's reason under the field", async () => {
    fetchMock.mockResolvedValue(
      new Response(JSON.stringify({ status: 400, errors: { gtmId: ["settings.tag_gtm_invalid"] } }), { status: 400, headers: { "content-type": "application/problem+json" } }),
    );
    render(<MarketingTagsForm locale="en" texts={texts} tags={noTags} />);
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);
    await waitFor(() => expect(screen.getByText(texts.settingsErrors.tag_gtm_invalid)).toBeTruthy());
  });
});
