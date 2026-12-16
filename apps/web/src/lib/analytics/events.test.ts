import { describe, expect, it, vi } from "vitest";
import { itemsEvent, lineItems, shopItem, trackEvent, type AnalyticsWindow } from "./events";

const lamp = shopItem({ number: 1006, name: "Lamp", price: 12.5, quantity: 2, variant: "LAMP-RED" });

describe("shop events", () => {
  it("builds GA4 e-commerce items and the value", () => {
    expect(lamp).toEqual({ item_id: "1006", item_name: "Lamp", price: 12.5, quantity: 2, item_variant: "LAMP-RED" });
    expect(itemsEvent("view_item", "EUR", [lamp, shopItem({ number: 7, name: "Pot", price: 0.1 })]).ecommerce.value).toBe(25.1);
    expect(lineItems([{ number: 7, name: "Pot", variantSku: null, unitPrice: 10, quantity: 3 }], (p) => p * 2)).toEqual([{ item_id: "7", item_name: "Pot", price: 20, quantity: 3 }]);
  });

  it("pushes to the dataLayer after clearing the last e-commerce object", () => {
    const w: AnalyticsWindow = { __osConsentReady: true };
    const event = itemsEvent("add_to_cart", "EUR", [lamp]);
    trackEvent(event, w);
    expect(w.dataLayer).toEqual([{ ecommerce: null }, event]);
  });

  it("passes events to the loaded tags", () => {
    const w: AnalyticsWindow = { gtag: vi.fn(), fbq: vi.fn(), _paq: [], __osGa4Direct: true, __osConsentReady: true };
    trackEvent(itemsEvent("purchase", "EUR", [lamp], { transaction_id: "1001", value: 30, shipping: 5 }), w);
    expect(w.gtag).toHaveBeenCalledWith("event", "purchase", expect.objectContaining({ transaction_id: "1001" }));
    expect(w.fbq).toHaveBeenCalledWith("track", "Purchase", expect.objectContaining({ content_ids: ["1006"], value: 30, currency: "EUR", num_items: 2 }));
    expect(w._paq).toEqual([
      ["addEcommerceItem", "1006", "Lamp", [], 12.5, 2],
      ["trackEcommerceOrder", "1001", 30, undefined, undefined, 5],
    ]);
  });

  it("leaves gtag alone when GTM carries GA4, and lists have no Pixel event", () => {
    const w: AnalyticsWindow = { gtag: vi.fn(), fbq: vi.fn(), __osConsentReady: true };
    trackEvent(itemsEvent("view_item_list", "EUR", [lamp]), w);
    expect(w.gtag).not.toHaveBeenCalled();
    expect(w.fbq).not.toHaveBeenCalled();
  });
});
