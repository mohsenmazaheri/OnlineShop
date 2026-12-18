import { describe, expect, it } from "vitest";
import { fillText } from "./fill";

describe("fillText", () => {
  it("writes numbers in the reader's digits", () => {
    expect(fillText("{min} تا {max} روز کاری", { min: 2, max: 4 }, "fa")).toBe("۲ تا ۴ روز کاری");
    expect(fillText("{min}–{max} days", { min: 2, max: 4 }, "en")).toBe("2–4 days");
    expect(fillText("{count} products", { count: 12500 }, "de")).toBe("12.500 products");
  });

  it("puts strings in as they are, once", () => {
    expect(fillText("{error} on line {line}", { error: "{line}", line: 7 }, "en")).toBe("{line} on line 7");
  });

  it("leaves an unknown placeholder visible", () => {
    expect(fillText("{count} of {total}", { count: 1 }, "en")).toBe("1 of {total}");
  });
});
