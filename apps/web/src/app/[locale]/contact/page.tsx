import type { Metadata } from "next";
import { Suspense } from "react";
import { ContactForm } from "@/components/messages/ContactForm";
import { Icon } from "@/components/ui/Icon";
import { routeLocale } from "@/lib/account/page-helpers";
import { getCurrentUser } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";
import { buildAlternates, siteUrl } from "@/lib/seo/config";
import { contactJsonLd } from "@/lib/seo/contact";
import { jsonLdScript } from "@/lib/seo/product";
import { telHref } from "@/lib/store/settings";
import { loadStore } from "@/lib/store/load";

type Props = PageProps<"/[locale]/contact">;

/** The contact page exists in every shop language and is indexed. */
export async function generateMetadata({ params }: Props): Promise<Metadata> {
  const locale = routeLocale((await params).locale);
  const [dict, store] = await Promise.all([getDictionary(locale), loadStore()]);
  const alternates = buildAlternates("/contact", locale, store.locales, store.defaultLocale);
  const { contactTitle: title, contactDescription: description } = dict.messages;
  return {
    title,
    description,
    alternates,
    openGraph: { siteName: store.name, locale, type: "website", title, description, url: alternates.canonical as string },
  };
}

/** The shop's contact details (server-rendered, so they work without JavaScript) and the form. */
async function Contact({ locale, dict }: { locale: Locale; dict: Dictionary }) {
  const [store, user] = await Promise.all([loadStore(), getCurrentUser()]);
  const t = dict.messages;
  const site = siteUrl();
  const { contact } = store;
  const hasDetails = Boolean(contact.email || contact.phone || contact.address);
  return (
    <>
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{
          __html: jsonLdScript(contactJsonLd({ name: store.name, site, pageUrl: `${site}/${locale}/contact`, locale, title: t.contactTitle, contact })),
        }}
      />
      <div className="grid gap-6 lg:grid-cols-3">
        <section className="rounded-2xl border border-border bg-surface p-5 lg:col-span-2">
          <ContactForm locale={locale} texts={t} name={user?.displayName} email={user?.email} />
        </section>
        {hasDetails && (
          <section aria-labelledby="contact-other" className="flex flex-col gap-3 rounded-2xl border border-border bg-surface p-5 text-sm">
            <h2 id="contact-other" className="font-bold">
              {t.contactOther}
            </h2>
            {contact.phone && (
              <a href={telHref(contact.phone)} className="flex min-h-11 items-center gap-2 hover:text-primary">
                <Icon name="phone" size={18} />
                <bdi dir="ltr">{contact.phone}</bdi>
              </a>
            )}
            {contact.email && (
              <a href={`mailto:${contact.email}`} className="flex min-h-11 items-center gap-2 hover:text-primary">
                <Icon name="message" size={18} />
                <bdi dir="ltr">{contact.email}</bdi>
              </a>
            )}
            {contact.address && (
              <p className="flex items-start gap-2">
                <Icon name="pin" size={18} className="mt-0.5 shrink-0" />
                <span className="whitespace-pre-line">{contact.address}</span>
              </p>
            )}
          </section>
        )}
      </div>
    </>
  );
}

export default async function ContactPage({ params }: Props) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <main className="mx-auto flex w-full max-w-5xl flex-1 flex-col gap-4 px-4 py-8">
      <h1 className="text-2xl font-extrabold">{dict.messages.contactTitle}</h1>
      <p className="text-muted">{dict.messages.contactDescription}</p>
      <Suspense fallback={<div className="min-h-96" />}>
        <Contact locale={locale} dict={dict} />
      </Suspense>
    </main>
  );
}
