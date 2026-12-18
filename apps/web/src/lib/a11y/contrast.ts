/** WCAG 2.x colour arithmetic for tests of the design tokens (the shop's own colours, not the brand's). */

export type Rgb = [number, number, number];

/** "#abc" or "#aabbcc" → RGB channels; throws for anything else so a typo in globals.css fails the test. */
export function parseHex(hex: string): Rgb {
  const value = hex.replace("#", "");
  const full = value.length === 3 ? [...value].map((c) => c + c).join("") : value;
  if (!/^[0-9a-f]{6}$/i.test(full)) throw new Error(`Not a hex colour: ${hex}`);
  return [0, 2, 4].map((i) => parseInt(full.slice(i, i + 2), 16)) as Rgb;
}

/** CSS `color-mix(in srgb, a p%, b)`. */
export function mix(a: Rgb, b: Rgb, share: number): Rgb {
  return a.map((v, i) => v * share + b[i] * (1 - share)) as Rgb;
}

function luminance(color: Rgb): number {
  const [r, g, b] = color.map((v) => {
    const c = Math.round(v) / 255;
    return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

/** The contrast ratio of two colours (1 … 21); text needs 4.5 (AA), large text and UI parts 3. */
export function contrast(a: Rgb, b: Rgb): number {
  const [light, dark] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (light + 0.05) / (dark + 0.05);
}
