import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { ProductView } from "@/components/product/ProductView";
import { TrackEvent } from "@/components/analytics/TrackEvent";
import { itemsEvent, shopItem } from "@/lib/analytics/events";
import { ProductReviews } from "@/components/reviews/ProductReviews";
import { firstParam } from "@/lib/account/page-helpers";
import { getOfferTerms, getProduct, getProductReviews } from "@/lib/api/storefront";
import { productPath } from "@/lib/catalog/product-path";
import { imageVariant } from "@/lib/media/image";
import { convertAmount, isIsoCurrency, type DisplayCurrency } from "@/lib/currency/display";
import { loadDisplayCurrency } from "@/lib/currency/load";
import { currencyName } from "@/lib/i18n/display-names";
import { isLocale, type Locale } from "@/lib/i18n/config";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { absoluteUrl, jsonLdScript, productAlternates, productBreadcrumbJsonLd, productJsonLd } from "@/lib/seo/product";
import { siteUrl } from "@/lib/seo/config";
import { loadStore } from "@/lib/store/load";

type Params = PageProps<"/[locale]/p/[number]/[[...slug]]">["params"];

/** The product number from the URL, or null for anything that is not one. */
function parseNumber(value: string): number | null {
  return /^\d{1,15}$/.test(value) ? Number(value) : null;
}

/** Loads the product once per request for metadata and page (the fetcher is cached). Wrong slugs never get here: proxy.ts 301s them. */
async function load(params: Params) {
  const { locale, number: raw } = await params;
  const number = parseNumber(raw);
  if (!isLocale(locale) || number === null) return null;
  const store = await loadStore();
  const product = await getProduct(number, locale).catch(() => null);
  return product ? { locale, store, product } : null;
}

export async function generateMetadata({ params }: PageProps<"/[locale]/p/[number]/[[...slug]]">): Promise<Metadata> {
  const data = await load(params);
  if (!data) return { robots: { index: false, follow: false } };
  const { locale, store, product } = data;

  const { alternates, indexable } = productAlternates(product, locale, store.locales, store.defaultLocale, siteUrl());
  // The admin's search texts win; otherwise the name and the start of the description.
  const title = product.metaTitle || product.name;
  const description = product.metaDescription || product.description?.slice(0, 160);
  // Social networks don't show SVG previews: use the first raster image.
  const image = product.images.find((i) => !i.url.endsWith(".svg"))?.url;
  return {
    title,
    description,
    alternates,
    // A language without a translation shows default-language content: not indexed (canonical points to the default).
    robots: indexable ? undefined : { index: false, follow: true },
    openGraph: {
      siteName: store.name,
      locale,
      type: "website",
      title,
      description,
      url: alternates.canonical as string,
      // Link previews do not render SVG (the demo illustrations); uploaded photos are WebP.
      ...(image ? { images: [absoluteUrl(siteUrl(), imageVariant(image, 1200))] } : {}),
    },
  };
}

async function Product({ params, searchParams }: { params: Params; searchParams: Search }) {
  const data = await load(params);
  // Mid-stream 404: Next.js adds noindex; unknown numbers and unpublished products end here.
  if (!data) notFound();
  const { locale, store, product } = data;
  // ?reviews=N pages through the reviews (the canonical stays the plain product address).
  const reviewPage = Math.min(1000, Math.max(1, Number.parseInt(firstParam((await searchParams).reviews), 10) || 1));
  const [dict, { money }, reviews, terms] = await Promise.all([
    getDictionary(locale as Locale),
    loadDisplayCurrency(locale, store.currency),
    getProductReviews(product.number, reviewPage).catch(() => null),
    getOfferTerms().catch(() => null),
  ]);
  const path = productPath(locale, product.number, product.slug);
  const pageUrl = `${siteUrl()}${path}`;
  const offer = jsonLdCurrency(money);
  const shown = (reviews?.items ?? []).map((r) => ({
    author: r.authorName || dict.reviews.anonymous,
    rating: r.rating,
    title: r.title,
    body: r.body,
    date: r.createdUtc.slice(0, 10),
  }));

  return (
    <>
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{ __html: jsonLdScript(productJsonLd(product, pageUrl, offer.currency, siteUrl(), offer.priceOf, { items: shown }, terms)) }}
      />
      <script
        type="application/ld+json"
        dangerouslySetInnerHTML={{ __html: jsonLdScript(productBreadcrumbJsonLd(product, locale, siteUrl(), dict.product.home, pageUrl)) }}
      />
      <TrackEvent event={itemsEvent("view_item", store.currency, [shopItem({ number: product.number, name: product.name, price: product.price })])} />
      <ProductView product={product} locale={locale} money={money} baseName={currencyName(money.base, locale)} texts={dict.product} cartErrors={dict.cart.errors} />
      {reviews && (
        <div className="mt-8 border-t border-border pt-6">
          <ProductReviews
            reviews={reviews}
            number={product.number}
            path={path}
            locale={locale}
            texts={dict.reviews}
            errors={{ ...dict.account.errors, ...dict.reviews.errors }}
          />
        </div>
      )}
    </>
  );
}

type Search = PageProps<"/[locale]/p/[number]/[[...slug]]">["searchParams"];

/**
 * The structured-data price is the one on the screen (search engines compare them). A shop-defined currency such as
 * IRT is not ISO 4217, so structured data then keeps the base price and currency.
 */
function jsonLdCurrency(money: DisplayCurrency): { currency: string; priceOf: (basePrice: number) => number } {
  return isIsoCurrency(money.code)
    ? { currency: money.code, priceOf: (price) => convertAmount(price, money) }
    : { currency: money.base, priceOf: (price) => price };
}

/** Space-keeping placeholder with the page's layout (no shift when the product streams in). */
function ProductSkeleton() {
  return (
    <div aria-hidden className="flex flex-col gap-6">
      <div className="h-3 w-48 animate-pulse rounded bg-border" />
      <div className="grid gap-6 md:grid-cols-[minmax(0,5fr)_minmax(0,6fr)] lg:grid-cols-[minmax(0,5fr)_minmax(0,5fr)_minmax(0,3fr)]">
        <div className="aspect-square animate-pulse rounded-[calc(var(--radius)*1.75)] bg-border" />
        <div className="flex flex-col gap-3">
          <div className="h-7 w-4/5 animate-pulse rounded bg-border" />
          <div className="h-4 w-2/5 animate-pulse rounded bg-border" />
        </div>
        <div className="h-56 animate-pulse rounded-2xl bg-border md:col-span-2 lg:col-span-1" />
      </div>
    </div>
  );
}

/** Product page /{locale}/p/{number}/{slug} (docs/SEO-MARKETING.md): server-rendered, canonical, hreflang, JSON-LD. */
export default function ProductPage({ params, searchParams }: PageProps<"/[locale]/p/[number]/[[...slug]]">) {
  return (
    <main className="mx-auto w-full max-w-7xl flex-1 px-4 pt-4 md:px-6 md:pt-6">
      <Suspense fallback={<ProductSkeleton />}>
        <Product params={params} searchParams={searchParams} />
      </Suspense>
    </main>
  );
}
