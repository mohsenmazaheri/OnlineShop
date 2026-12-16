import type { StoreSettings } from "@/lib/store/settings";

/** An absolute address for a media path of the shop (logo). */
function absolute(site: string, url: string): string {
  return /^https?:\/\//.test(url) ? url : `${site}${url.startsWith("/") ? "" : "/"}${url}`;
}

/**
 * schema.org for the home page (docs/SEO-MARKETING.md §5): the shop as an OnlineStore (name, address of the home page,
 * logo, and only the contact details the footer shows) and the WebSite with its search, so search engines know the
 * shop's name and how to search it in this language.
 */
export function siteJsonLd(args: { store: Pick<StoreSettings, "name" | "contact" | "branding">; site: string; locale: string }) {
  const { store, site, locale } = args;
  const home = `${site}/${locale}`;
  const shop: Record<string, unknown> = { "@type": "OnlineStore", "@id": `${site}/#store`, name: store.name, url: home };
  if (store.branding.logoUrl) shop.logo = absolute(site, store.branding.logoUrl);
  if (store.contact.email) shop.email = store.contact.email;
  if (store.contact.phone) shop.telephone = store.contact.phone;
  if (store.contact.address) shop.address = store.contact.address;
  const website = {
    "@type": "WebSite",
    "@id": `${home}#website`,
    name: store.name,
    url: home,
    inLanguage: locale,
    publisher: { "@id": `${site}/#store` },
    potentialAction: {
      "@type": "SearchAction",
      target: { "@type": "EntryPoint", urlTemplate: `${home}/search?q={search_term_string}` },
      "query-input": "required name=search_term_string",
    },
  };
  return { "@context": "https://schema.org", "@graph": [shop, website] };
}
