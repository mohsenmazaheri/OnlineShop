import { describe, expect, it } from "vitest";
import { consentCookieString, needsChoice, optionalAllowed, readConsent } from "./consent";

describe("consent", () => {
  it("reads the saved choice", () => {
    expect(readConsent("os_cart_n=2; os_consent=all; theme=dark")).toBe("all");
    expect(readConsent("os_consent=necessary")).toBe("necessary");
    expect(readConsent("os_consent=maybe")).toBeNull();
    expect(readConsent("xos_consent=all")).toBeNull();
    expect(readConsent("")).toBeNull();
    expect(readConsent(undefined)).toBeNull();
  });

  it("saves the choice for a year", () => {
    expect(consentCookieString("all", true)).toBe("os_consent=all; Path=/; Max-Age=31536000; SameSite=Lax; Secure");
    expect(consentCookieString("necessary", false)).not.toContain("Secure");
  });

  it("lets optional tags run only after accepting, when the shop asks", () => {
    expect(optionalAllowed(false, null)).toBe(true);
    expect(optionalAllowed(true, null)).toBe(false);
    expect(optionalAllowed(true, "necessary")).toBe(false);
    expect(optionalAllowed(true, "all")).toBe(true);
    expect(needsChoice(true, null)).toBe(true);
    expect(needsChoice(true, "necessary")).toBe(false);
    expect(needsChoice(false, null)).toBe(false);
  });
});
