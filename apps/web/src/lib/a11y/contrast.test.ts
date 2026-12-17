import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import { contrast, mix, parseHex } from "./contrast";

describe("contrast", () => {
  it("follows the WCAG formula", () => {
    expect(contrast(parseHex("#000"), parseHex("#fff"))).toBeCloseTo(21, 5);
    expect(contrast(parseHex("#777777"), parseHex("#ffffff"))).toBeCloseTo(4.48, 2);
    expect(mix(parseHex("#ff0000"), parseHex("#0000ff"), 0.25)).toEqual([63.75, 0, 191.25]);
    expect(() => parseHex("red")).toThrow();
  });
});

describe("tint tiles in globals.css", () => {
  const css = readFileSync(resolve(__dirname, "../../app/globals.css"), "utf8");
  const token = (block: string, name: string) => parseHex(new RegExp(`--${name}:\\s*(#[0-9a-f]{3,6})`, "i").exec(block)![1]);
  const light = css.slice(css.indexOf(":root"));
  const dark = css.slice(css.indexOf(":root[data-theme=\"dark\"]"));
  const tints = [...css.matchAll(/\.tint-(\d) \{ --tint: (#[0-9a-f]{6}); \}/gi)].map((m) => parseHex(m[2]));
  const rule = /\.tint \{\s*background: color-mix\(in srgb, var\(--tint\) (\d+)%, var\(--surface\)\);\s*color: color-mix\(in srgb, var\(--tint\) (\d+)%, var\(--foreground\)\);/.exec(css)!;
  const [background, text] = [Number(rule[1]) / 100, Number(rule[2]) / 100];

  it.each([
    ["light", light],
    ["dark", dark],
  ])("keep their text at 4.5:1 or more in the %s theme (WCAG 1.4.3)", (_, block) => {
    expect(tints).toHaveLength(8);
    for (const tint of tints) {
      const bg = mix(tint, token(block, "surface"), background);
      const fg = mix(tint, token(block, "foreground"), text);
      expect(contrast(fg, bg)).toBeGreaterThanOrEqual(4.5);
    }
  });
});
