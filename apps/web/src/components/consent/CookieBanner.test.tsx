// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { consentChangedEvent } from "@/lib/consent/consent";
import { CookieBanner, CookieSettingsButton } from "./CookieBanner";

const texts = en.consent;

function clearCookie() {
  document.cookie = "os_consent=; Path=/; Max-Age=0";
}

beforeEach(clearCookie);
afterEach(() => {
  cleanup();
  clearCookie();
});

describe("CookieBanner", () => {
  it("asks until the visitor chooses, then remembers the choice", () => {
    const changed = vi.fn();
    window.addEventListener(consentChangedEvent, changed);
    render(<CookieBanner required texts={texts} privacyHref="/en/privacy" />);

    expect(screen.getByRole("link", { name: texts.privacy }).getAttribute("href")).toBe("/en/privacy");
    fireEvent.click(screen.getByRole("button", { name: texts.necessaryOnly }));

    expect(document.cookie).toContain("os_consent=necessary");
    expect((changed.mock.calls[0][0] as CustomEvent).detail).toBe("necessary");
    expect(screen.queryByRole("heading", { name: texts.title })).toBeNull();
    window.removeEventListener(consentChangedEvent, changed);
  });

  it("opens again from the footer so the choice can be changed", () => {
    document.cookie = "os_consent=necessary; Path=/";
    render(
      <>
        <CookieBanner required texts={texts} privacyHref={null} />
        <CookieSettingsButton label={texts.settings} />
      </>,
    );
    expect(screen.queryByRole("heading", { name: texts.title })).toBeNull();

    act(() => fireEvent.click(screen.getByRole("button", { name: texts.settings })));
    fireEvent.click(screen.getByRole("button", { name: texts.acceptAll }));
    expect(document.cookie).toContain("os_consent=all");
    expect(screen.queryByRole("heading", { name: texts.title })).toBeNull();
  });

  it("stays away when the shop does not ask", () => {
    render(<CookieBanner required={false} texts={texts} privacyHref={null} />);
    expect(screen.queryByRole("heading", { name: texts.title })).toBeNull();
  });
});
