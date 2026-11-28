import type { components } from "@/lib/api/schema";
import { convertAmount, type DisplayCurrency } from "@/lib/currency/display";

export type CheckoutCurrency = components["schemas"]["CheckoutCurrency"];

/** The currencies an order can be in (from the checkout view), as display currencies over the base one. */
export function checkoutCurrencies(currencies: CheckoutCurrency[], base: DisplayCurrency): (DisplayCurrency & { gateways: CheckoutCurrency["gateways"] })[] {
  const list = currencies.map((c) => ({
    code: c.code,
    symbol: c.symbol,
    decimals: c.decimals,
    roundingStep: c.roundingStep,
    rate: c.code === base.code ? 1 : c.rate,
    isBase: c.code === base.code,
    base: base.code,
    gateways: c.gateways,
  }));
  return list.some((c) => c.isBase) ? list : [{ ...base, gateways: [] }, ...list];
}

/** The visitor's display currency when the order can be in it, else the base currency. */
export function preferredCurrency<T extends { code: string; isBase: boolean }>(currencies: T[], preferred: string | null | undefined): T {
  return currencies.find((c) => c.code === preferred) ?? currencies.find((c) => c.isBase) ?? currencies[0];
}

/** A line as the order will charge it: the unit price converted (rounded to the currency's step), times the quantity. */
export function convertedLineTotal(unitPrice: number, quantity: number, currency: DisplayCurrency): number {
  const unit = convertAmount(unitPrice, currency);
  // Remove floating-point noise from the multiplication, keeping the currency's decimals.
  return Number((unit * quantity).toFixed(Math.max(currency.decimals, 2)));
}
