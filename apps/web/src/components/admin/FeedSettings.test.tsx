// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import type { FeedView } from "@/lib/admin/feeds";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { FeedSettings } from "./FeedSettings";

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

const feeds: FeedView[] = [
  {
    key: "google",
    name: "Google Merchant Center",
    market: "Any",
    kind: "File",
    on: true,
    available: true,
    addresses: [
      { locale: "fa", currency: "IRR", url: "https://shop.test/api/v1/feeds/google/fa/IRR.xml" },
      { locale: "en", currency: "IRR", url: "https://shop.test/api/v1/feeds/google/en/IRR.xml" },
    ],
  },
  { key: "torob", name: "Torob", market: "Iran", kind: "Api", on: true, available: false, addresses: [{ locale: null, currency: null, url: "https://shop.test/api/v1/feeds/torob" }] },
  { key: "emalls", name: "Emalls", market: "Iran", kind: "Api", on: false, available: true, addresses: [{ locale: null, currency: null, url: "https://shop.test/api/v1/feeds/emalls" }] },
];

describe("FeedSettings", () => {
  it("shows each feed's switch, state, hint and addresses", () => {
    render(<FeedSettings locale="en" texts={texts} feeds={feeds} languages={{ fa: "فارسی", en: "English" }} />);

    expect((screen.getByLabelText(`Google Merchant Center: ${texts.feedsOn}`) as HTMLInputElement).checked).toBe(true);
    expect((screen.getByLabelText(`Emalls: ${texts.feedsOn}`) as HTMLInputElement).checked).toBe(false);
    expect(screen.getByText(texts.feedHints.torob)).toBeTruthy();
    expect(screen.getByText(texts.feedStates.unavailable)).toBeTruthy();
    expect(screen.getByText(texts.feedsUnavailable)).toBeTruthy();
    expect(screen.getByText(texts.feedsAddresses.replace("{count}", "2"))).toBeTruthy();
    expect((screen.getByLabelText(`Torob: ${texts.feedsAddress}`) as HTMLInputElement).value).toBe("https://shop.test/api/v1/feeds/torob");
    expect(screen.getAllByDisplayValue(/\/api\/v1\/feeds\/google\//)).toHaveLength(2);
    expect(screen.getByLabelText("Google Merchant Center: English, IRR")).toBeTruthy();
  });

  it("copies an address", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
    render(<FeedSettings locale="en" texts={texts} feeds={feeds} languages={{ fa: "فارسی", en: "English" }} />);

    fireEvent.click(screen.getAllByRole("button", { name: texts.feedsCopy })[2]);
    await waitFor(() => expect(screen.getByRole("button", { name: texts.feedsCopied })).toBeTruthy());
    expect(writeText).toHaveBeenCalledWith("https://shop.test/api/v1/feeds/torob");
  });

  it("saves the switches with PUT", async () => {
    fetchMock.mockResolvedValue(new Response(JSON.stringify(feeds), { status: 200 }));
    render(<FeedSettings locale="en" texts={texts} feeds={feeds} languages={{ fa: "فارسی", en: "English" }} />);

    fireEvent.click(screen.getByLabelText(`Google Merchant Center: ${texts.feedsOn}`));
    fireEvent.click(screen.getByLabelText(`Emalls: ${texts.feedsOn}`));
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);

    await waitFor(() => expect(screen.getByText(texts.saved)).toBeTruthy());
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, init.method]).toEqual(["/api/v1/admin/feeds", "PUT"]);
    expect(JSON.parse(init.body as string)).toEqual({ off: ["google"] });
    expect(router.refresh).toHaveBeenCalled();
  });
});
