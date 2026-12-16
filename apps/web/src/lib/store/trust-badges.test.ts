import { describe, expect, it } from "vitest";
import { isTrustBadgeUrl, toTrustBadges } from "./trust-badges";

const link = "https://trustseal.enamad.ir/?id=1&Code=a";
const image = "https://trustseal.enamad.ir/logo.aspx?id=1&Code=a";

describe("trust badges", () => {
  it("allows only https addresses of the issuers", () => {
    expect(isTrustBadgeUrl(image)).toBe(true);
    expect(isTrustBadgeUrl("https://logo.samandehi.ir/logo.aspx?id=1")).toBe(true);
    expect(isTrustBadgeUrl("http://trustseal.enamad.ir/logo.aspx")).toBe(false);
    expect(isTrustBadgeUrl("https://trustseal.enamad.ir.evil.test/logo.aspx")).toBe(false);
    expect(isTrustBadgeUrl("https://a@trustseal.enamad.ir/")).toBe(false);
    expect(isTrustBadgeUrl("https://trustseal.enamad.ir:8443/")).toBe(false);
    expect(isTrustBadgeUrl("javascript:alert(1)")).toBe(false);
    expect(isTrustBadgeUrl(undefined)).toBe(false);
  });

  it("keeps valid seals and drops the rest", () => {
    expect(toTrustBadges([{ name: " eNamad ", linkUrl: link, imageUrl: image }, { name: "x", linkUrl: link, imageUrl: "https://cdn.test/a.png" }, { name: "", linkUrl: link, imageUrl: image }])).toEqual([
      { name: "eNamad", linkUrl: link, imageUrl: image },
    ]);
    expect(toTrustBadges(null)).toEqual([]);
  });
});
