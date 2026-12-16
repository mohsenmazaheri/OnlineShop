/** The legal roles a content page can have (API LegalPage), in the order the footer lists them. */
export const legalRoles = ["Terms", "Privacy", "Imprint", "Returns"] as const;

export type LegalRole = (typeof legalRoles)[number];

export type FooterLink = { title: string; slug: string; legal?: string | null };

/** The address of a content page. */
export const pageHref = (locale: string, slug: string) => `/${locale}/${encodeURIComponent(slug)}`;

/** The footer's pages split into the legal ones (in role order) and the others (as the API sent them). */
export function splitFooterPages<T extends FooterLink>(pages: readonly T[]): { legal: T[]; other: T[] } {
  const rank = (page: T) => legalRoles.indexOf(page.legal as LegalRole);
  return {
    legal: pages.filter((p) => rank(p) >= 0).sort((a, b) => rank(a) - rank(b)),
    other: pages.filter((p) => rank(p) < 0),
  };
}

/** The address of the page with a legal role, or null when the shop has none (published). */
export function legalHref(locale: string, pages: readonly FooterLink[], role: LegalRole): string | null {
  const page = pages.find((p) => p.legal === role);
  return page ? pageHref(locale, page.slug) : null;
}
