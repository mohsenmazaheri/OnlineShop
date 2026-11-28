import { describe, expect, it } from "vitest";
import { checkoutCurrencies, convertedLineTotal, preferredCurrency } from "./currency";

const eur = { code: "EUR", symbol: null, decimals: 2, roundingStep: 0.01, rate: 1, isBase: true, base: "EUR" };
const usd = { code: "USD", symbol: null, decimals: 2, roundingStep: 0.01, rate: 1.08, gateways: [{ key: "test", name: "Test" }] };

describe("checkout currencies", () => {
  it("are the view's currencies over the base one, the base always there", () => {
    const list = checkoutCurrencies([{ ...eur, gateways: [] }, usd], eur);
    expect(list.map((c) => [c.code, c.isBase, c.rate])).toEqual([["EUR", true, 1], ["USD", false, 1.08]]);
    expect(checkoutCurrencies([], eur).map((c) => c.code)).toEqual(["EUR"]);
  });

  it("start in the visitor's currency when the order can be in it", () => {
    const list = checkoutCurrencies([{ ...eur, gateways: [] }, usd], eur);
    expect(preferredCurrency(list, "USD").code).toBe("USD");
    expect(preferredCurrency(list, "AMD").code).toBe("EUR");
    expect(preferredCurrency(list, null).code).toBe("EUR");
  });

  it("charge a line as the converted unit price times the quantity", () => {
    const [, dollars] = checkoutCurrencies([{ ...eur, gateways: [] }, usd], eur);
    expect(convertedLineTotal(19.99, 3, dollars)).toBe(64.77); // 21.59 × 3, without floating-point noise
    expect(convertedLineTotal(19.99, 3, eur)).toBe(59.97);
  });
});
