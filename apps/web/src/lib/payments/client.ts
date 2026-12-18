import type { components } from "@/lib/api/schema";

export type PaymentRedirect = components["schemas"]["PaymentRedirect"];
export type PaymentGateway = components["schemas"]["PaymentGatewayView"];

/** What the API says about a payment on the way back from the gateway (`?payment=…` on the order page). */
export type PaymentOutcome = "paid" | "failed" | "canceled" | "pending";

const outcomes: readonly PaymentOutcome[] = ["paid", "failed", "canceled", "pending"];

/** The `?payment=` outcome the API's return redirect added, or null for anything unknown. */
export function paymentOutcome(value: unknown): PaymentOutcome | null {
  return typeof value === "string" && (outcomes as readonly string[]).includes(value) ? (value as PaymentOutcome) : null;
}

/**
 * Where to start paying an order, from its path after the locale: the customer's own ("account/orders/1001") or a
 * guest's signed link ("order/1001?key=…", the key travels on).
 */
export function paymentEndpoint(orderPath: string): `/api/v1/${string}` | null {
  const own = /^account\/orders\/(\d{1,15})$/.exec(orderPath);
  if (own) return `/api/v1/account/orders/${own[1]}/payments`;
  const guest = /^order\/(\d{1,15})\?key=([^&]+)$/.exec(orderPath);
  return guest ? `/api/v1/orders/${guest[1]}/payments?key=${guest[2]}` : null;
}

/** The translated name of a gateway, else the gateway's own name. */
export function gatewayLabel(gateway: Pick<PaymentGateway, "key" | "name">, names: Record<string, string>): string {
  return names[gateway.key] ?? gateway.name;
}

/**
 * Sends the browser to the gateway: an address, or a form posted to it (some banks only take a POST). Only http(s)
 * addresses are followed.
 */
export function followPaymentRedirect(
  redirect: PaymentRedirect,
  doc: Document = document,
  navigate: (url: string) => void = (url) => window.location.assign(url),
): boolean {
  let url: URL;
  try {
    url = new URL(redirect.url, doc.baseURI);
  } catch {
    return false;
  }
  if (url.protocol !== "https:" && url.protocol !== "http:") return false;
  if (redirect.method === "Get") {
    navigate(url.href);
    return true;
  }
  const form = doc.createElement("form");
  form.method = "post";
  form.action = url.href;
  for (const [name, value] of Object.entries(redirect.fields ?? {})) {
    const input = doc.createElement("input");
    input.type = "hidden";
    input.name = name;
    input.value = value;
    form.appendChild(input);
  }
  doc.body.appendChild(form);
  form.submit();
  return true;
}
