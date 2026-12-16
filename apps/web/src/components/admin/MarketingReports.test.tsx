// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import type { ChannelReport, NotFoundRow, SearchTermsReport } from "@/lib/admin/analytics";
import { formatMoney } from "@/lib/i18n/format-money";

const { router, nav } = vi.hoisted(() => ({ router: { refresh: vi.fn() }, nav: {} }));
vi.mock("next/navigation", () => ({ useRouter: () => router, ...nav }));

import { AnalyticsTabs } from "./AnalyticsTabs";
import { ChannelReportView, SearchTermsView } from "./MarketingReports";
import { NotFoundList } from "./NotFoundList";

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

const channels: ChannelReport = {
  from: "2026-03-01",
  to: "2026-03-30",
  currency: "EUR",
  firstTouch: false,
  orders: 3,
  paidOrders: 2,
  sales: 200,
  channels: [
    { channel: "Email", orders: 2, paidOrders: 1, sales: 150 },
    { channel: "Unknown", orders: 1, paidOrders: 1, sales: 50 },
  ],
  campaigns: [{ source: "news", medium: "email", campaign: "may", channel: "Email", orders: 2, paidOrders: 1, sales: 150 }],
};

describe("ChannelReportView", () => {
  it("names the channels, shows each share as a number and lists the campaigns", () => {
    render(<ChannelReportView locale="en" texts={texts} report={channels} />);
    const table = screen.getByRole("heading", { name: texts.channelsByLast }).parentElement!;
    const email = within(table).getByRole("rowheader", { name: texts.channels.Email }).closest("tr")!;
    expect(within(email).getByText("75%")).toBeTruthy();
    expect(within(email).getAllByText(formatMoney(150, "EUR", "en")).length).toBeGreaterThan(0);
    expect(screen.getByText("may")).toBeTruthy();
  });

  it("says when there were no campaigns", () => {
    render(<ChannelReportView locale="en" texts={texts} report={{ ...channels, firstTouch: true, campaigns: [] }} />);
    expect(screen.getByRole("heading", { name: texts.channelsByFirst })).toBeTruthy();
    expect(screen.getByText(texts.channelsNoCampaigns)).toBeTruthy();
  });
});

describe("SearchTermsView", () => {
  it("links each phrase to the shop's search in its language", () => {
    const report: SearchTermsReport = {
      terms: 2,
      searches: 13,
      zeroResults: 4,
      top: [{ locale: "fa", term: "گوشی", searches: 9, zeroResults: 0, lastSearchedUtc: "2026-03-01T10:00:00Z" }],
      notFound: [{ locale: "en", term: "airpod", searches: 4, zeroResults: 4, lastSearchedUtc: "2026-03-01T10:00:00Z" }],
    };
    render(<SearchTermsView locale="en" texts={texts} report={report} />);
    expect(screen.getByRole("link", { name: "airpod" }).getAttribute("href")).toBe("/en/search?q=airpod");
    expect(screen.getByRole("link", { name: "گوشی" }).getAttribute("href")).toBe(`/fa/search?q=${encodeURIComponent("گوشی")}`);
    expect(screen.getByRole("link", { name: texts.searchSynonyms }).getAttribute("href")).toBe("/en/admin/seo#synonyms");
  });
});

describe("NotFoundList", () => {
  const rows: NotFoundRow[] = [
    { path: "/fa/p/9/old", hits: 5, firstSeenUtc: "2026-03-01T10:00:00Z", lastSeenUtc: "2026-03-02T10:00:00Z", lastReferrer: "google.com", hasRedirect: false },
    { path: "/fa/gone", hits: 1, firstSeenUtc: "2026-03-01T10:00:00Z", lastSeenUtc: "2026-03-01T10:00:00Z", lastReferrer: null, hasRedirect: true },
  ];

  it("offers a redirect for uncovered addresses and forgets one", async () => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));
    render(<NotFoundList locale="en" texts={texts} rows={rows} canManage />);

    expect(screen.getAllByRole("link", { name: texts.notFoundRedirect })).toHaveLength(1);
    expect(screen.getByRole("link", { name: texts.notFoundRedirect }).getAttribute("href")).toBe("/en/admin/seo?from=%2Ffa%2Fp%2F9%2Fold#redirects");
    expect(screen.getByText(texts.notFoundCovered)).toBeTruthy();

    fireEvent.click(screen.getAllByRole("button", { name: texts.notFoundForget })[0]);
    await waitFor(() => expect(router.refresh).toHaveBeenCalled());
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, init.method]).toEqual(["/api/v1/admin/analytics/not-found?path=%2Ffa%2Fp%2F9%2Fold", "DELETE"]);
  });

  it("shows no actions without catalog.manage, and says when the list is empty", () => {
    const { rerender } = render(<NotFoundList locale="en" texts={texts} rows={rows} canManage={false} />);
    expect(screen.queryByRole("button", { name: texts.notFoundForget })).toBeNull();
    rerender(<NotFoundList locale="en" texts={texts} rows={[]} canManage />);
    expect(screen.getByText(texts.notFoundEmpty)).toBeTruthy();
  });
});

describe("AnalyticsTabs", () => {
  it("marks the current report", () => {
    render(<AnalyticsTabs locale="en" texts={texts} current="search" />);
    expect(screen.getByRole("link", { name: texts.analyticsTabs.search }).getAttribute("aria-current")).toBe("page");
    expect(screen.getByRole("link", { name: texts.analyticsTabs.notFound }).getAttribute("href")).toBe("/en/admin/analytics/not-found");
  });
});
