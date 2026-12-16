import Link from "next/link";
import type { Locale } from "@/lib/i18n/config";
import { nativeLanguageName } from "@/lib/i18n/display-names";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { pageHref, splitFooterPages, type FooterLink } from "@/lib/content/legal";
import { telHref, type StoreContact } from "@/lib/store/settings";
import type { TrustBadge } from "@/lib/store/trust-badges";
import { CookieSettingsButton } from "@/components/consent/CookieBanner";
import { NewsletterForm } from "@/components/messages/NewsletterForm";
import { Icon } from "@/components/ui/Icon";
import { Brand } from "./Brand";
import { InstallPrompt } from "./InstallPrompt";

type Props = {
  locale: Locale;
  storeName: string;
  locales: readonly Locale[];
  description: string;
  texts: Dictionary["footer"];
  /** The current year, formatted by the caller (Persian calendar and digits for fa). */
  year: string;
  logoUrl?: string | null;
  /** Content pages the admin listed in the footer ("about") and the legal pages (terms, privacy, Impressum). */
  pages?: readonly FooterLink[];
  /** The shop's contact details from its settings (nothing is shown for what is not set). */
  contact?: StoreContact;
  /** Trust seals (eNamad): the issuer's image linking to its check page. */
  trustBadges?: readonly TrustBadge[];
  /** The "cookie settings" label, when the shop asks for cookie consent. */
  cookieSettings?: string | null;
  /** Texts of the newsletter sign-up; without them the form is left out. */
  newsletter?: Dictionary["messages"];
};

const linkClass = "flex min-h-9 items-center text-inverse-foreground hover:text-white";

/** The dark band at the bottom of every page: about the shop, the main links, languages and the copyright line. */
export function SiteFooter({ locale, storeName, locales, description, texts, year, logoUrl, pages = [], contact, trustBadges = [], cookieSettings, newsletter }: Props) {
  const { legal, other } = splitFooterPages(pages);
  const shopping = [
    { href: `/${locale}#categories`, label: texts.categories },
    { href: `/${locale}/search`, label: texts.search },
    { href: `/${locale}/cart`, label: texts.cart },
  ];
  const account = [
    { href: `/${locale}/account`, label: texts.myAccount },
    { href: `/${locale}/account/addresses`, label: texts.addresses },
    { href: `/${locale}/account/privacy`, label: texts.privacy },
  ];

  const about = [
    { href: `/${locale}/blog`, label: texts.blog },
    ...other.map((p) => ({ href: pageHref(locale, p.slug), label: p.title })),
    { href: `/${locale}/contact`, label: texts.contact },
  ];

  return (
    <footer className="mt-12 bg-inverse text-sm text-inverse-foreground print:hidden">
      <div className="mx-auto flex max-w-7xl flex-col gap-8 px-4 pt-10 pb-6 md:px-6">
        <div className="flex flex-wrap gap-x-8 gap-y-8 md:gap-x-12">
          <div className="flex min-w-64 flex-[2] flex-col gap-3">
            <Brand locale={locale} name={storeName} inverse logoUrl={logoUrl} />
            <p className="max-w-sm">{description}</p>
            {contact && (contact.address || contact.phone || contact.email) && (
              <address className="flex max-w-sm flex-col gap-1 not-italic" aria-label={texts.contact}>
                {contact.address && (
                  <span className="flex items-start gap-2">
                    <Icon name="pin" size={16} className="mt-0.5 shrink-0" />
                    <span className="whitespace-pre-line">{contact.address}</span>
                  </span>
                )}
                {contact.phone && (
                  <a href={telHref(contact.phone)} className="flex min-h-9 items-center gap-2 hover:text-white">
                    <Icon name="phone" size={16} className="shrink-0" />
                    <bdi dir="ltr">{contact.phone}</bdi>
                  </a>
                )}
                {contact.email && (
                  <a href={`mailto:${contact.email}`} className="flex min-h-9 items-center gap-2 hover:text-white">
                    <Icon name="message" size={16} className="shrink-0" />
                    <bdi dir="ltr">{contact.email}</bdi>
                  </a>
                )}
              </address>
            )}
            {trustBadges.length > 0 && (
              <ul aria-label={texts.trust} className="flex flex-wrap gap-2">
                {trustBadges.map((badge) => (
                  <li key={badge.imageUrl}>
                    {/* The issuer checks the shop's address from the referrer, so it is sent (origin only). */}
                    <a href={badge.linkUrl} target="_blank" rel="noopener" referrerPolicy="origin" className="block rounded-lg bg-white p-1">
                      {/* eslint-disable-next-line @next/next/no-img-element -- the seal must load from the issuer's own server */}
                      <img src={badge.imageUrl} alt={badge.name} width={80} height={80} loading="lazy" referrerPolicy="origin" className="h-20 w-20 object-contain" />
                    </a>
                  </li>
                ))}
              </ul>
            )}
            <div className="max-w-sm">
              <InstallPrompt texts={texts} />
            </div>
          </div>
          <FooterLinks title={texts.shopping} links={shopping} />
          <FooterLinks title={texts.account} links={account} />
          <FooterLinks title={texts.aboutShop} links={about} />
        </div>
        {newsletter && <NewsletterForm locale={locale} texts={newsletter} />}
        <div className="flex flex-wrap items-center justify-between gap-3 border-t border-inverse-border pt-5 text-xs">
          <span>
            © {year} {storeName} — {texts.rights}
          </span>
          {(legal.length > 0 || cookieSettings) && (
            <nav aria-label={texts.legal}>
              <ul className="flex flex-wrap gap-x-4 gap-y-1">
                {legal.map((p) => (
                  <li key={p.slug}>
                    <Link href={pageHref(locale, p.slug)} className="inline-flex min-h-9 items-center hover:text-white">
                      {p.title}
                    </Link>
                  </li>
                ))}
                {cookieSettings && (
                  <li>
                    <CookieSettingsButton label={cookieSettings} className="inline-flex min-h-9 cursor-pointer items-center hover:text-white" />
                  </li>
                )}
              </ul>
            </nav>
          )}
          {locales.length > 1 && (
            <nav aria-label={texts.languages}>
              <ul className="flex flex-wrap gap-x-3 gap-y-1">
                {locales.map((code) => (
                  <li key={code}>
                    <Link
                      href={`/${code}`}
                      hrefLang={code}
                      lang={code}
                      aria-current={code === locale ? "true" : undefined}
                      className="inline-flex min-h-9 items-center hover:text-white aria-[current]:font-bold aria-[current]:text-white"
                    >
                      {nativeLanguageName(code)}
                    </Link>
                  </li>
                ))}
              </ul>
            </nav>
          )}
        </div>
      </div>
    </footer>
  );
}

function FooterLinks({ title, links }: { title: string; links: { href: string; label: string }[] }) {
  return (
    <nav aria-label={title} className="flex min-w-36 flex-1 flex-col gap-1">
      <h2 className="mb-1 text-base font-bold text-white">{title}</h2>
      <ul>
        {links.map((link) => (
          <li key={link.href}>
            <Link href={link.href} className={linkClass}>
              {link.label}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  );
}
