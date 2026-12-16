/**
 * Shop events in the GA4 e-commerce shape, pushed to window.dataLayer (GTM reads them there) and passed on to the tags
 * the shop loaded: GA4 on its own (gtag), Meta Pixel (fbq) and Matomo (_paq). Before consent no tag is loaded, so the
 * events only sit in the page's own array. Amounts are in the shop's base currency, as the API sends them.
 */
export type ShopItem = { item_id: string; item_name: string; price: number; quantity: number; item_variant?: string };

export type ShopEventName = "view_item_list" | "view_item" | "add_to_cart" | "begin_checkout" | "add_payment_info" | "purchase";

export type ShopEvent = {
  event: ShopEventName;
  ecommerce: { currency: string; value?: number; items: ShopItem[]; transaction_id?: string; shipping?: number; tax?: number; item_list_name?: string; payment_type?: string };
};

type Fn = (...args: unknown[]) => void;

export type AnalyticsWindow = {
  dataLayer?: unknown[];
  gtag?: Fn;
  fbq?: Fn;
  _paq?: unknown[][];
  /** Set by the loader when GA4 runs without GTM (then events go to gtag too). */
  __osGa4Direct?: boolean;
  /** Events fired before Consent Mode started; the loader replays them after its default (Google wants that first). */
  __osPending?: ShopEvent[];
  /** Set by the loader once the Consent Mode default is in the dataLayer. */
  __osConsentReady?: boolean;
};

/** A product as an event item (the variant's SKU as its variant). */
export function shopItem(item: { number: number; name: string; price: number; quantity?: number; variant?: string | null }): ShopItem {
  return {
    item_id: String(item.number),
    item_name: item.name,
    price: item.price,
    quantity: item.quantity ?? 1,
    ...(item.variant ? { item_variant: item.variant } : {}),
  };
}

/** An event about some items, its value the items' total. */
export function itemsEvent(event: ShopEventName, currency: string, items: ShopItem[], extra: Partial<ShopEvent["ecommerce"]> = {}): ShopEvent {
  const value = Math.round(items.reduce((sum, i) => sum + i.price * i.quantity, 0) * 100) / 100;
  return { event, ecommerce: { currency, value, items, ...extra } };
}

const pixelNames: Partial<Record<ShopEventName, string>> = {
  view_item: "ViewContent",
  add_to_cart: "AddToCart",
  begin_checkout: "InitiateCheckout",
  add_payment_info: "AddPaymentInfo",
  purchase: "Purchase",
};

/** Records the event for the tags (the previous e-commerce object cleared first, as GA4 asks). */
export function trackEvent(e: ShopEvent, w: AnalyticsWindow = window as unknown as AnalyticsWindow): void {
  // A page's effects can run before the layout's analytics (it waits for the store settings).
  if (!w.__osConsentReady) {
    (w.__osPending ??= []).push(e);
    return;
  }
  w.dataLayer ??= [];
  w.dataLayer.push({ ecommerce: null });
  w.dataLayer.push(e);

  if (w.__osGa4Direct && typeof w.gtag === "function") w.gtag("event", e.event, e.ecommerce);

  const pixel = pixelNames[e.event];
  if (pixel && typeof w.fbq === "function") {
    w.fbq("track", pixel, {
      content_ids: e.ecommerce.items.map((i) => i.item_id),
      content_type: "product",
      value: e.ecommerce.value,
      currency: e.ecommerce.currency,
      num_items: e.ecommerce.items.reduce((n, i) => n + i.quantity, 0),
    });
  }

  if (Array.isArray(w._paq) && (e.event === "add_to_cart" || e.event === "purchase")) {
    for (const i of e.ecommerce.items) w._paq.push(["addEcommerceItem", i.item_id, i.item_name, [], i.price, i.quantity]);
    if (e.event === "purchase") w._paq.push(["trackEcommerceOrder", e.ecommerce.transaction_id, e.ecommerce.value, undefined, e.ecommerce.tax, e.ecommerce.shipping]);
    else w._paq.push(["trackEcommerceCartUpdate", e.ecommerce.value]);
  }
}

/** Cart or order lines as items, their price passed through <paramref>price</paramref> (a currency conversion). */
export function lineItems(
  lines: readonly { number: number; name: string; variantSku: string | null; unitPrice: number; quantity: number }[],
  price: (amount: number) => number = (amount) => amount,
): ShopItem[] {
  return lines.map((l) => shopItem({ number: l.number, name: l.name, price: price(l.unitPrice), quantity: l.quantity, variant: l.variantSku }));
}
