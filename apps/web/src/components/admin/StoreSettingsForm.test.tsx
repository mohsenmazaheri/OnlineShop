// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import type { StoreSettingsAdmin } from "@/lib/admin/settings";

const { router } = vi.hoisted(() => ({ router: { refresh: vi.fn() } }));
vi.mock("next/navigation", () => ({ useRouter: () => router }));

import { StoreSettingsForm } from "./StoreSettingsForm";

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

const settings: StoreSettingsAdmin = {
  name: null,
  configuredName: "Configured Shop",
  contactEmail: "shop@example.com",
  contactPhone: null,
  address: null,
  timeZone: "Asia/Tehran",
  emailSignUp: { on: true, available: true },
  phoneSignUp: { on: true, available: false },
  guestCheckout: { on: false, available: true },
  sms: { on: true, available: false },
  logins: [{ key: "google", name: "google", on: true }],
  gateways: [{ key: "zarinpal", name: "ZarinPal", on: false }],
  cookieConsent: false,
  orderAlerts: true,
};

describe("StoreSettingsForm", () => {
  it("shows what the deployment offers and why the rest is off", () => {
    render(<StoreSettingsForm locale="en" texts={texts} settings={settings} timeZones={["Asia/Tehran", "Europe/Berlin"]} />);

    expect((screen.getByLabelText(texts.settingsName) as HTMLInputElement).placeholder).toBe("Configured Shop");
    expect((screen.getByLabelText(texts.settingsTimeZone) as HTMLSelectElement).value).toBe("Asia/Tehran");
    const phone = screen.getByLabelText(texts.settingsPhoneSignUp) as HTMLInputElement;
    expect([phone.disabled, phone.checked]).toEqual([true, false]);
    expect(screen.getByText(texts.settingsNeedsSms)).toBeTruthy();
    expect((screen.getByLabelText(texts.settingsGuestCheckout) as HTMLInputElement).checked).toBe(false);
    expect((screen.getByLabelText("Sign in with Google") as HTMLInputElement).checked).toBe(true);
    expect((screen.getByLabelText("ZarinPal") as HTMLInputElement).checked).toBe(false);
  });

  it("saves with PUT and refreshes the storefront", async () => {
    fetchMock.mockImplementation(async (url: string) =>
      url.startsWith("/api/v1/admin/settings") ? new Response(JSON.stringify(settings), { status: 200 }) : new Response(null, { status: 204 }),
    );
    render(<StoreSettingsForm locale="en" texts={texts} settings={settings} timeZones={["Asia/Tehran"]} />);

    fireEvent.click(screen.getByLabelText("ZarinPal"));
    fireEvent.click(screen.getByLabelText("Sign in with Google"));
    fireEvent.click(screen.getByLabelText(texts.settingsCookieConsent));
    // Order alerts are on: turning them off is saved.
    fireEvent.click(screen.getByLabelText(texts.settingsOrderAlerts));
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);

    await waitFor(() => expect(screen.getByText(texts.saved)).toBeTruthy());
    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect([url, init.method]).toEqual(["/api/v1/admin/settings", "PUT"]);
    expect(JSON.parse(init.body as string)).toMatchObject({
      contactEmail: "shop@example.com",
      timeZone: "Asia/Tehran",
      emailSignUp: true,
      phoneSignUp: true,
      guestCheckout: false,
      sms: true,
      loginsOff: ["google"],
      gatewaysOff: [],
      cookieConsent: true,
      orderAlerts: false,
    });
    expect(router.refresh).toHaveBeenCalled();
  });

  it("shows the API's message under the field", async () => {
    fetchMock.mockResolvedValueOnce(
      new Response(JSON.stringify({ status: 400, errors: { contactEmail: ["settings.email_invalid"] } }), {
        status: 400,
        headers: { "content-type": "application/problem+json" },
      }),
    );
    render(<StoreSettingsForm locale="en" texts={texts} settings={settings} timeZones={[]} />);
    fireEvent.submit(screen.getByRole("button", { name: texts.save }).closest("form")!);
    await waitFor(() => expect(screen.getByText(texts.settingsErrors.email_invalid)).toBeTruthy());
  });
});
