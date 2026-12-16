import { describe, expect, it } from "vitest";
import { ga4Direct, hasTags, isMatomoUrl, noTags, tagSources, tagsAllowedOn, toMarketingTags } from "./tags";

describe("marketing tags", () => {
  it("keeps only well-formed ids", () => {
    expect(toMarketingTags({ gtmId: "GTM-AB12CD", ga4Id: "G-XYZ1234", metaPixelId: "1234567", matomoUrl: "https://stats.shop.test/", matomoSiteId: "3" })).toEqual({
      gtmId: "GTM-AB12CD",
      ga4Id: "G-XYZ1234",
      metaPixelId: "1234567",
      matomoUrl: "https://stats.shop.test/",
      matomoSiteId: "3",
    });
    expect(toMarketingTags({ gtmId: "GTM-x\"><script>", ga4Id: "UA-1-1", metaPixelId: "12ab", matomoUrl: "javascript:alert(1)/", matomoSiteId: "3" })).toEqual(noTags);
    // Matomo needs both parts.
    expect(toMarketingTags({ matomoUrl: "https://stats.shop.test/" }).matomoUrl).toBeNull();
    expect(toMarketingTags(null)).toEqual(noTags);
  });

  it("checks Matomo addresses like the API", () => {
    expect(isMatomoUrl("https://shop.test/matomo/")).toBe(true);
    expect(isMatomoUrl("http://shop.test/")).toBe(false);
    expect(isMatomoUrl("https://shop.test/?a=1/")).toBe(false);
    expect(isMatomoUrl("https://shop.test")).toBe(false);
  });

  it("loads GA4 on its own only without GTM", () => {
    expect(ga4Direct({ ...noTags, ga4Id: "G-XYZ1234" })).toBe(true);
    expect(ga4Direct({ ...noTags, ga4Id: "G-XYZ1234", gtmId: "GTM-AB12CD" })).toBe(false);
    expect(hasTags(noTags)).toBe(false);
  });

  it("lists only the hosts of the tags that are set", () => {
    expect(tagSources(noTags)).toEqual({ script: [], connect: [], img: [] });
    const sources = tagSources({ ...noTags, metaPixelId: "1234567", matomoUrl: "https://stats.shop.test/m/", matomoSiteId: "1" });
    expect(sources.script).toEqual(["https://connect.facebook.net", "https://stats.shop.test"]);
    expect(sources.connect).toContain("https://www.facebook.com");
    expect(tagSources({ ...noTags, gtmId: "GTM-AB12CD" }).script).toEqual(["https://www.googletagmanager.com"]);
  });

  it("keeps tags out of the admin panel only", () => {
    expect(tagsAllowedOn("/fa/admin")).toBe(false);
    expect(tagsAllowedOn("/en/admin/settings")).toBe(false);
    expect(tagsAllowedOn("/fa/administrator-guide")).toBe(true);
    expect(tagsAllowedOn("/fa/checkout")).toBe(true);
  });
});
