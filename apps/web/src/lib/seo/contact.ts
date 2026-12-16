import type { StoreContact } from "@/lib/store/settings";

/**
 * schema.org ContactPage for the contact page: the shop as an Organization with only the contact details it shows
 * (nothing that is not on the page).
 */
export function contactJsonLd(args: { name: string; site: string; pageUrl: string; locale: string; title: string; contact: StoreContact }) {
  const { name, site, pageUrl, locale, title, contact } = args;
  const organization: Record<string, unknown> = { "@type": "Organization", name, url: `${site}/${locale}` };
  if (contact.email) organization.email = contact.email;
  if (contact.phone) organization.telephone = contact.phone;
  if (contact.address) organization.address = contact.address;
  return { "@context": "https://schema.org", "@type": "ContactPage", name: title, url: pageUrl, inLanguage: locale, mainEntity: organization };
}
