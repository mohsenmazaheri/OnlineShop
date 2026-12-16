/**
 * The visitor's cookie choice (the EU's cookie banner, store setting "cookieConsent"). Only optional cookies and tags
 * (analytics, marketing: phase 10e) wait for it; the shop's own necessary cookies (session, cart, language, currency,
 * theme) never do. The choice is a readable first-party cookie, kept for a year and changeable from the footer.
 */
export const consentCookie = "os_consent";

export type ConsentChoice = "all" | "necessary";

/** Sent on window when the visitor chooses (detail: the choice). */
export const consentChangedEvent = "os-consent-change";

/** Sent on window to show the banner again ("cookie settings" in the footer). */
export const consentOpenEvent = "os-consent-open";

const maxAge = 60 * 60 * 24 * 365;

/** The saved choice from a Cookie header or document.cookie, or null when the visitor has not chosen. */
export function readConsent(cookies: string | null | undefined): ConsentChoice | null {
  for (const part of (cookies ?? "").split(";")) {
    const [name, ...rest] = part.trim().split("=");
    if (name !== consentCookie) continue;
    const value = rest.join("=");
    return value === "all" || value === "necessary" ? value : null;
  }
  return null;
}

/** The document.cookie assignment that saves a choice. */
export function consentCookieString(choice: ConsentChoice, secure: boolean): string {
  return `${consentCookie}=${choice}; Path=/; Max-Age=${maxAge}; SameSite=Lax${secure ? "; Secure" : ""}`;
}

/**
 * Whether optional cookies and tags may run: always when the shop does not ask (its market does not require it), else
 * only after "accept all".
 */
export function optionalAllowed(required: boolean, choice: ConsentChoice | null): boolean {
  return !required || choice === "all";
}

/** Whether the banner must be shown: the shop asks and the visitor has not chosen yet. */
export function needsChoice(required: boolean, choice: ConsentChoice | null): boolean {
  return required && choice === null;
}
