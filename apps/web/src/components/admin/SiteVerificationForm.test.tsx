// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { noVerification } from "@/lib/seo/verification";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { SiteVerificationForm } from "./SiteVerificationForm";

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

describe("SiteVerificationForm", () => {
  it("saves both codes and refreshes the storefront", async () => {
    fetchMock.mockImplementation(async (url: string) => (url.startsWith("/api/") ? Response.json(noVerification) : new Response(null, { status: 204 })));
    render(<SiteVerificationForm locale="en" texts={texts} codes={{ google: "abcdefgh123", bing: null }} />);

    expect((screen.getByLabelText(texts.settingsVerificationGoogle) as HTMLInputElement).value).toBe("abcdefgh123");
    fireEvent.change(screen.getByLabelText(texts.settingsVerificationBing), { target: { value: '<meta name="msvalidate.01" content="0123456789ABCDEF" />' } });
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);

    await waitFor(() => expect(screen.getByText(texts.saved)).toBeTruthy());
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, init.method]).toEqual(["/api/v1/admin/settings/verification", "PUT"]);
    expect(JSON.parse(init.body as string)).toEqual({ google: "abcdefgh123", bing: '<meta name="msvalidate.01" content="0123456789ABCDEF" />' });
    expect(router.refresh).toHaveBeenCalled();
  });

  it("shows the API's reason under the field", async () => {
    fetchMock.mockResolvedValue(
      new Response(JSON.stringify({ status: 400, errors: { google: ["settings.verification_google_invalid"] } }), { status: 400, headers: { "content-type": "application/problem+json" } }),
    );
    render(<SiteVerificationForm locale="en" texts={texts} codes={noVerification} />);
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);
    await waitFor(() => expect(screen.getByText(texts.settingsErrors.verification_google_invalid)).toBeTruthy());
  });
});
