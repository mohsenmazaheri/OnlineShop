import { describe, expect, it } from "vitest";
import { noVerification, toSiteVerification, verificationMetadata, verificationRequest } from "./verification";

describe("toSiteVerification", () => {
  it("keeps well-formed codes only", () => {
    expect(toSiteVerification({ google: "Ab_12-cdEFgh34", bing: "0123456789ABCDEF" })).toEqual({ google: "Ab_12-cdEFgh34", bing: "0123456789ABCDEF" });
    expect(toSiteVerification({ google: '"><script>', bing: "short" })).toEqual(noVerification);
    expect(toSiteVerification(null)).toEqual(noVerification);
  });
});

describe("verificationMetadata", () => {
  it("gives Next.js the Google tag and Bing's msvalidate.01", () => {
    expect(verificationMetadata({ google: "Ab_12-cdEFgh34", bing: "0123456789ABCDEF" })).toEqual({
      google: "Ab_12-cdEFgh34",
      other: { "msvalidate.01": "0123456789ABCDEF" },
    });
    expect(verificationMetadata({ google: null, bing: "0123456789ABCDEF" })).toEqual({ other: { "msvalidate.01": "0123456789ABCDEF" } });
    expect(verificationMetadata(noVerification)).toBeUndefined();
  });
});

describe("verificationRequest", () => {
  it("reads the form, empty as null", () => {
    const form = new FormData();
    form.set("google", "  abcdefgh12 ");
    form.set("bing", " ");
    expect(verificationRequest(form)).toEqual({ google: "abcdefgh12", bing: null });
  });
});
