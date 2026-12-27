import { afterEach, describe, expect, it, vi } from "vitest";
import en from "@/lib/i18n/dictionaries/en.json";
import { imageProblem, photoSide, searchByImage, shrinkPhoto, shrunkSize } from "./photo";

afterEach(() => vi.unstubAllGlobals());

describe("shrunkSize", () => {
  it("keeps the longest side at most the photo size and never enlarges", () => {
    expect(shrunkSize(4000, 3000)).toEqual({ width: photoSide, height: 384 });
    expect(shrunkSize(1000, 2000)).toEqual({ width: 256, height: photoSide });
    expect(shrunkSize(300, 200)).toEqual({ width: 300, height: 200 });
    expect(shrunkSize(0, 0)).toEqual({ width: 1, height: 1 });
  });
});

describe("shrinkPhoto", () => {
  const original = new File(["raw"], "IMG_0001.HEIC", { type: "image/heic" });

  it("sends a small JPEG drawn from the upright picture", async () => {
    const close = vi.fn();
    vi.stubGlobal("createImageBitmap", vi.fn(() => Promise.resolve({ width: 2048, height: 1024, close })));
    const draw = vi.fn(() => Promise.resolve(new Blob(["jpeg"], { type: "image/jpeg" })));

    const photo = await shrinkPhoto(original, draw);

    expect(draw).toHaveBeenCalledWith(expect.anything(), photoSide, 256);
    expect(photo.name).toBe("photo.jpg");
    expect(photo.type).toBe("image/jpeg");
    expect(close).toHaveBeenCalled();
  });

  it("sends the original when the browser cannot read or draw it", async () => {
    vi.stubGlobal("createImageBitmap", vi.fn(() => Promise.reject(new DOMException("unsupported", "InvalidStateError"))));
    expect(await shrinkPhoto(original, vi.fn())).toBe(original);

    vi.stubGlobal("createImageBitmap", vi.fn(() => Promise.resolve({ width: 10, height: 10 })));
    expect(await shrinkPhoto(original, () => Promise.resolve(null))).toBe(original);
  });
});

describe("searchByImage", () => {
  it("uploads the photo with the language", async () => {
    const upload = vi.fn(() => Promise.resolve({ ok: true as const, data: { products: [] } }));
    const photo = new File(["jpeg"], "photo.jpg", { type: "image/jpeg" });

    await searchByImage(photo, "fa", upload as never);

    expect(upload).toHaveBeenCalledWith("/api/v1/catalog/image-search?locale=fa", photo);
  });
});

describe("imageProblem", () => {
  const texts = en.header;

  it("explains the API's reasons, too many searches and anything else", () => {
    expect(imageProblem({ status: 400, code: "image_search.invalid", fieldErrors: {} }, texts)).toBe(texts.imageErrors.invalid);
    expect(imageProblem({ status: 404, code: "image_search.unavailable", fieldErrors: {} }, texts)).toBe(texts.imageErrors.unavailable);
    expect(imageProblem({ status: 429, fieldErrors: {} }, texts)).toBe(texts.imageBusy);
    expect(imageProblem({ status: 400, code: "image_search.unknown", fieldErrors: {} }, texts)).toBe(texts.imageFailed);
    expect(imageProblem({ status: 0, code: "network", fieldErrors: {} }, texts)).toBe(texts.imageFailed);
  });
});
