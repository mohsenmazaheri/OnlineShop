import { describe, expect, it } from "vitest";
import { imageVariant, isDemoPhoto, isMediaUrl, isShopImage } from "./image";

const key = "0123456789abcdef0123456789abcdef";

describe("imageVariant", () => {
  it("switches the size of an uploaded image", () => {
    expect(imageVariant(`/api/v1/media/${key}/1200.webp`, 300)).toBe(`/api/v1/media/${key}/300.webp`);
    expect(imageVariant(`/api/v1/media/${key}/600.webp`, 1200)).toBe(`/api/v1/media/${key}/1200.webp`);
  });

  it("switches the size of a demo picture", () => {
    expect(imageVariant("/demo/products/kettle/1200.webp", 300)).toBe("/demo/products/kettle/300.webp");
  });

  it("leaves other addresses alone", () => {
    expect(imageVariant("/images/kettle/1200.webp", 300)).toBe("/images/kettle/1200.webp");
    expect(imageVariant("https://cdn.example.com/a/1200.webp", 300)).toBe("https://cdn.example.com/a/1200.webp");
  });
});

describe("isMediaUrl", () => {
  it("accepts only API media addresses", () => {
    expect(isMediaUrl(`/api/v1/media/${key}/300.webp`)).toBe(true);
    expect(isMediaUrl(`/api/v1/media/${key}/999.webp`)).toBe(false);
    expect(isMediaUrl("javascript:alert(1)")).toBe(false);
    expect(isMediaUrl(null)).toBe(false);
  });
});

describe("isShopImage", () => {
  it("accepts uploaded images and the demo's pictures, nothing else", () => {
    expect(isShopImage(`/api/v1/media/${key}/300.webp`)).toBe(true);
    expect(isShopImage("/demo/brand/logo/300.webp")).toBe(true);
    for (const url of ["/demo/../a/300.webp", "/demo/brand/logo/300.webp?x", "/demo/brand/logo/900.webp", "https://x.example/demo/brand/logo/300.webp", null, undefined]) {
      expect(isDemoPhoto(url)).toBe(false);
      expect(isShopImage(url)).toBe(false);
    }
  });
});
