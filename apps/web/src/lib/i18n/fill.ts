import { formatNumber } from "./format-money";

/**
 * Puts values into a dictionary text's `{placeholders}`: numbers in the reader's digits and separators (Persian
 * "۳ تا ۵", not "3 تا 5"), strings as they are. Never `String(n)` a number into a text. One pass, so a value that
 * itself contains braces is not filled again; an unknown placeholder stays visible.
 */
export function fillText(template: string, values: Readonly<Record<string, number | string>>, locale: string): string {
  return template.replace(/\{(\w+)\}/g, (whole, key: string) => {
    const value = values[key];
    if (value === undefined) return whole;
    return typeof value === "number" ? formatNumber(value, locale) : value;
  });
}
