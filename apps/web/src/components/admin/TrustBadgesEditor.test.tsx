// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { TrustBadgesEditor } from "./TrustBadgesEditor";

const texts = en.admin;
const fetchMock = vi.fn();
const snippet = `<a href='https://trustseal.enamad.ir/?id=1&amp;Code=x'><img src='https://trustseal.enamad.ir/logo.aspx?id=1&amp;Code=x'></a>`;

beforeEach(() => {
  fetchMock.mockReset();
  router.refresh.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("TrustBadgesEditor", () => {
  it("fills both addresses from a pasted snippet and saves the list", async () => {
    fetchMock.mockImplementation(async (url: string, init: RequestInit) =>
      url === "/api/v1/admin/settings/badges" ? new Response(init.body as string, { status: 200 }).json().then((b) => new Response(JSON.stringify(b.badges), { status: 200 })) : new Response(null, { status: 204 }),
    );
    render(<TrustBadgesEditor locale="fa" texts={texts} badges={[]} />);
    expect(screen.getByText(texts.settingsBadgesEmpty)).toBeTruthy();

    fireEvent.click(screen.getByRole("button", { name: texts.settingsBadgeAdd }));
    fireEvent.change(screen.getByLabelText(texts.settingsBadgeName), { target: { value: "eNamad" } });
    fireEvent.change(screen.getByLabelText(texts.settingsBadgeLink), { target: { value: snippet } });
    expect((screen.getByLabelText(texts.settingsBadgeImage) as HTMLInputElement).value).toBe("https://trustseal.enamad.ir/logo.aspx?id=1&Code=x");
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);

    await waitFor(() => expect(screen.getByText(texts.saved)).toBeTruthy());
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, init.method]).toEqual(["/api/v1/admin/settings/badges", "PUT"]);
    expect(JSON.parse(init.body as string)).toEqual({ badges: [{ name: "eNamad", linkUrl: "https://trustseal.enamad.ir/?id=1&Code=x", imageUrl: "https://trustseal.enamad.ir/logo.aspx?id=1&Code=x" }] });
    expect(router.refresh).toHaveBeenCalled();
  });

  it("shows the API's reason for refusing", async () => {
    fetchMock.mockResolvedValue(
      new Response(JSON.stringify({ status: 400, errors: { "badges[0].ImageUrl": ["settings.badge_image_invalid"] } }), { status: 400, headers: { "content-type": "application/problem+json" } }),
    );
    render(<TrustBadgesEditor locale="fa" texts={texts} badges={[{ name: "x", linkUrl: "https://trustseal.enamad.ir/", imageUrl: "https://x.test/a.png" }]} />);
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);
    await waitFor(() => expect(screen.getByText(texts.settingsErrors.badge_image_invalid)).toBeTruthy());

    fireEvent.click(screen.getByRole("button", { name: texts.settingsBadgeRemove }));
    expect(screen.getByText(texts.settingsBadgesEmpty)).toBeTruthy();
  });
});
