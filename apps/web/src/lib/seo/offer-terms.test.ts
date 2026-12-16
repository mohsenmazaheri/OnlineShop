import { describe, expect, it } from "vitest";
import { offerTermsJsonLd, shippingCost, type OfferTerms, type ShippingTerms } from "./offer-terms";

const post: ShippingTerms = { countries: ["DE", "AT"], cost: 5, costPerKg: 2, freeOver: 100, minDays: 2, maxDays: 4 };
const courier: ShippingTerms = { countries: ["AT"], cost: 9, costPerKg: 0, freeOver: null, minDays: null, maxDays: null };
const terms: OfferTerms = { shipping: [post, courier], returnCountries: ["DE", "AT"], returnDays: 14 };

describe("shippingCost", () => {
  it("adds every started kilogram to the fixed cost and is free from the threshold on", () => {
    expect(shippingCost(post, 50, 1200)).toBe(9);
    expect(shippingCost(post, 50, null)).toBe(5);
    expect(shippingCost(post, 100, 5000)).toBe(0);
    expect(shippingCost(courier, 1000, 3000)).toBe(9);
  });
});

describe("offerTermsJsonLd", () => {
  it("describes each delivery method for this item and the return window", () => {
    const ld = offerTermsJsonLd(terms, 50, 1200, "USD", (p) => p * 2) as { shippingDetails: Record<string, unknown>[]; hasMerchantReturnPolicy: unknown };
    expect(ld.shippingDetails).toHaveLength(2);
    expect(ld.shippingDetails[0]).toEqual({
      "@type": "OfferShippingDetails",
      shippingRate: { "@type": "MonetaryAmount", value: "18", currency: "USD" },
      shippingDestination: [
        { "@type": "DefinedRegion", addressCountry: "DE" },
        { "@type": "DefinedRegion", addressCountry: "AT" },
      ],
      deliveryTime: {
        "@type": "ShippingDeliveryTime",
        handlingTime: { "@type": "QuantitativeValue", minValue: 0, maxValue: 0, unitCode: "DAY" },
        transitTime: { "@type": "QuantitativeValue", minValue: 2, maxValue: 4, unitCode: "DAY" },
      },
    });
    // Unknown delivery days: no delivery time rather than a made-up one.
    expect(ld.shippingDetails[1].deliveryTime).toBeUndefined();
    expect(ld.hasMerchantReturnPolicy).toEqual({
      "@type": "MerchantReturnPolicy",
      applicableCountry: ["DE", "AT"],
      returnPolicyCategory: "https://schema.org/MerchantReturnFiniteReturnWindow",
      merchantReturnDays: 14,
      returnMethod: "https://schema.org/ReturnByMail",
    });
  });

  it("writes one method as an object and no returns as not permitted", () => {
    const ld = offerTermsJsonLd({ shipping: [post], returnCountries: ["IR"], returnDays: 0 }, 150, 0, "IRR") as { shippingDetails: { shippingRate: { value: string } }; hasMerchantReturnPolicy: unknown };
    expect(ld.shippingDetails.shippingRate.value).toBe("0");
    expect(ld.hasMerchantReturnPolicy).toEqual({
      "@type": "MerchantReturnPolicy",
      applicableCountry: ["IR"],
      returnPolicyCategory: "https://schema.org/MerchantReturnNotPermitted",
    });
  });

  it("adds nothing without terms or delivery methods", () => {
    expect(offerTermsJsonLd(null, 10, null, "EUR")).toEqual({});
    expect(offerTermsJsonLd({ shipping: [], returnCountries: [], returnDays: 14 }, 10, null, "EUR")).toEqual({});
  });
});
