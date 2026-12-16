import type { components } from "@/lib/api/schema";

export type OfferTerms = components["schemas"]["OfferTerms"];
export type ShippingTerms = components["schemas"]["ShippingTerms"];

/** What one product's offer costs to send by a method (the API's CheckoutPricing.ShippingCost for one item). */
export function shippingCost(method: ShippingTerms, price: number, weightGrams: number | null): number {
  if (method.freeOver !== null && price >= method.freeOver) return 0;
  const kilograms = Math.ceil(Math.max(0, weightGrams ?? 0) / 1000);
  return method.cost + method.costPerKg * kilograms;
}

const days = (min: number, max: number) => ({ "@type": "QuantitativeValue", minValue: min, maxValue: max, unitCode: "DAY" });

/**
 * schema.org `shippingDetails` and `hasMerchantReturnPolicy` of one offer (Google merchant listings,
 * docs/SEO-MARKETING.md §5): every delivery method with its cost for this item alone and the countries it serves, and
 * the shop's return window. Amounts go through `priceOf`, like the offer's price, so they are in the same currency.
 * The method's delivery days are the whole time (handling 0 days). Empty when the shop has no terms (nothing invented).
 */
export function offerTermsJsonLd(
  terms: OfferTerms | null,
  price: number,
  weightGrams: number | null,
  currency: string,
  priceOf: (basePrice: number) => number = (p) => p,
): Record<string, unknown> {
  if (!terms) return {};
  const shipping = terms.shipping.map((method) => ({
    "@type": "OfferShippingDetails",
    shippingRate: { "@type": "MonetaryAmount", value: String(priceOf(shippingCost(method, price, weightGrams))), currency },
    shippingDestination: method.countries.map((country) => ({ "@type": "DefinedRegion", addressCountry: country })),
    ...(method.minDays !== null || method.maxDays !== null
      ? {
          deliveryTime: {
            "@type": "ShippingDeliveryTime",
            handlingTime: days(0, 0),
            transitTime: days(method.minDays ?? method.maxDays ?? 0, method.maxDays ?? method.minDays ?? 0),
          },
        }
      : {}),
  }));
  const returns =
    terms.returnCountries.length === 0
      ? null
      : {
          "@type": "MerchantReturnPolicy",
          applicableCountry: terms.returnCountries,
          ...(terms.returnDays > 0
            ? {
                returnPolicyCategory: "https://schema.org/MerchantReturnFiniteReturnWindow",
                merchantReturnDays: terms.returnDays,
                returnMethod: "https://schema.org/ReturnByMail",
              }
            : { returnPolicyCategory: "https://schema.org/MerchantReturnNotPermitted" }),
        };
  return {
    ...(shipping.length > 0 ? { shippingDetails: shipping.length === 1 ? shipping[0] : shipping } : {}),
    ...(returns ? { hasMerchantReturnPolicy: returns } : {}),
  };
}
