import Link from "next/link";
import { Fragment } from "react";
import { CompareButton } from "@/components/compare/CompareButton";
import { WishlistButton } from "@/components/wishlist/WishlistButton";
import { productPath } from "@/lib/catalog/product-path";
import { productCrumbs } from "@/lib/seo/product";
import { Countdown } from "./Countdown";
import { RatingLine } from "./ProductCard";
import { AddToCartButton } from "@/components/cart/AddToCartButton";
import type { ErrorTexts } from "@/lib/account/problems";
import type { ProductDetail } from "@/lib/api/storefront";
import { brandOf, formatSpecValue } from "@/lib/catalog/specs";
import type { DisplayCurrency } from "@/lib/currency/display";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { Price } from "./Price";
import { ProductGallery } from "./ProductGallery";
import { SpecTable } from "./SpecTable";
import { VariantPicker } from "./VariantPicker";

type Props = {
  product: ProductDetail;
  locale: string;
  money: DisplayCurrency;
  /** Name of the base currency, for the "approximate price" note when another currency is shown. */
  baseName: string;
  texts: Dictionary["product"];
  /** Messages for refused cart adds (dict.cart.errors). */
  cartErrors: ErrorTexts;
};

/**
 * The product page body (Digikala-style structure: breadcrumb, image, title with key facts, a price box; then the
 * description and the full specifications). Pure presentation; the page loads the data and writes the metadata.
 */
export function ProductView({ product, locale, money, baseName, texts, cartErrors }: Props) {
  // Older data may keep the brand as a "brand" spec; the brand itself wins.
  const brand = product.brand?.name ?? brandOf(product.specs);
  const keyFacts = product.specs.filter((s) => s.inSummary && !(product.brand && s.code === "brand")).slice(0, 6);
  const hasVariants = product.variants.length > 0;

  return (
    <article className="flex flex-col gap-6 md:gap-8">
      <nav aria-label={texts.breadcrumb} className="text-xs text-muted">
        <ol className="flex flex-wrap items-center gap-1.5">
          <li>
            <Link href={`/${locale}`} className="hover:text-primary">
              {texts.home}
            </Link>
          </li>
          {productCrumbs(locale, product).map((crumb) => (
            <Fragment key={crumb.path}>
              <li aria-hidden>/</li>
              <li>
                <Link href={crumb.path} className="hover:text-primary">
                  {crumb.name}
                </Link>
              </li>
            </Fragment>
          ))}
        </ol>
      </nav>

      <div className="grid gap-6 md:grid-cols-[minmax(0,5fr)_minmax(0,6fr)] lg:grid-cols-[minmax(0,5fr)_minmax(0,5fr)_minmax(0,3fr)]">
        <ProductGallery images={product.images} videos={product.videos} name={product.name} label={texts.images} videoLabel={texts.video} />

        <div className="flex flex-col gap-4">
          <h1 className="text-xl leading-snug font-extrabold md:text-2xl">{product.name}</h1>
          {product.ratingCount > 0 && (
            <a href="#reviews" className="w-fit hover:text-primary">
              <RatingLine average={product.ratingAverage} count={product.ratingCount} locale={locale} label={texts.ratingLabel} />
            </a>
          )}
          {brand && (
            <p className="text-sm">
              <span className="text-muted">{texts.brand}: </span>
              <span className="font-bold text-primary">{brand}</span>
            </p>
          )}
          {!hasVariants && (
            <p className="text-xs text-muted">
              {texts.sku}: <span dir="ltr">{product.sku}</span>
            </p>
          )}
          {keyFacts.length > 0 && (
            <section aria-labelledby="facts-heading" className="flex flex-col gap-2">
              <h2 id="facts-heading" className="text-sm font-bold">
                {texts.keyFacts}
              </h2>
              <ul className="flex flex-col gap-1.5 text-sm">
                {keyFacts.map((fact) => (
                  <li key={fact.code} className="flex gap-2">
                    <span aria-hidden className="mt-2 h-1.5 w-1.5 shrink-0 rounded-full bg-primary" />
                    <span>
                      <span className="text-muted">{fact.name}: </span>
                      {formatSpecValue(fact, locale, texts)}
                    </span>
                  </li>
                ))}
              </ul>
            </section>
          )}
        </div>

        <aside aria-label={texts.price} className="flex h-fit flex-col gap-4 rounded-2xl border border-border bg-surface p-4 md:col-span-2 lg:col-span-1">
          {hasVariants ? (
            <VariantPicker axes={product.variantAxes} variants={product.variants} money={money} locale={locale} texts={texts} number={product.number} cartErrors={cartErrors} />
          ) : (
            <>
              <Price price={product.price} compareAtPrice={product.compareAtPrice} money={money} locale={locale} texts={texts} size="lg" />
              <p className={`flex items-center gap-2 text-sm font-medium ${product.inStock ? "text-success" : "text-danger"}`}>
                <span aria-hidden className="h-2 w-2 rounded-full bg-current" />
                {product.inStock ? texts.inStock : texts.outOfStock}
              </p>
            </>
          )}
          {product.saleEndsUtc && <Countdown endsUtc={product.saleEndsUtc} locale={locale} texts={texts} className="text-danger" />}
          {!money.isBase && <p className="text-xs text-muted">{texts.approximate.replace("{base}", baseName)}</p>}
          {/* With variants the picker holds the button, since it knows the chosen variant. */}
          {!hasVariants && <AddToCartButton locale={locale} number={product.number} inStock={product.inStock} texts={texts} errors={cartErrors} />}
          <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-1">
            <WishlistButton locale={locale} number={product.number} returnPath={productPath(locale, product.number, product.slug)} texts={texts} />
            <CompareButton locale={locale} number={product.number} category={product.category.slug} texts={texts} />
          </div>
        </aside>
      </div>

      {product.description && (
        <section aria-labelledby="description-heading" className="flex flex-col gap-2">
          <h2 id="description-heading" className="text-lg font-extrabold">
            {texts.description}
          </h2>
          <p className="max-w-3xl leading-loose">{product.description}</p>
        </section>
      )}

      <SpecTable specs={product.specs} locale={locale} texts={texts} heading={texts.specs} />
    </article>
  );
}
