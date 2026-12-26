import { describe, expect, it } from "vitest";
import { featureOn, toFeatures } from "./features";

describe("optional features", () => {
  it("keeps the keys this build knows, once each", () => {
    expect(toFeatures(["imageSearch", "teleport", "imageSearch", 3, null])).toEqual(["imageSearch"]);
    expect(toFeatures(["assistant", "imageSearch"])).toEqual(["assistant", "imageSearch"]);
    expect(toFeatures(null)).toEqual([]);
    expect(toFeatures(undefined)).toEqual([]);
  });

  it("says whether one is on", () => {
    expect(featureOn({ features: ["imageSearch"] }, "imageSearch")).toBe(true);
    expect(featureOn({ features: [] }, "imageSearch")).toBe(false);
  });
});
