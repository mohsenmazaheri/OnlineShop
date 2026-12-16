import { describe, expect, it } from "vitest";
import { contactJsonLd } from "./contact";

describe("contactJsonLd", () => {
  it("describes the shop with the details it shows", () => {
    const data = contactJsonLd({
      name: "Shop",
      site: "https://shop.test",
      pageUrl: "https://shop.test/en/contact",
      locale: "en",
      title: "Contact us",
      contact: { email: "hi@shop.test", phone: null, address: "Main St 1" },
    });
    expect(data).toEqual({
      "@context": "https://schema.org",
      "@type": "ContactPage",
      name: "Contact us",
      url: "https://shop.test/en/contact",
      inLanguage: "en",
      mainEntity: { "@type": "Organization", name: "Shop", url: "https://shop.test/en", email: "hi@shop.test", address: "Main St 1" },
    });
  });
});
