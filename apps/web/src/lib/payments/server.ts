import "server-only";
import { apiGet } from "@/lib/api/client";
import type { PaymentGateway } from "./client";

/** The gateways an amount in the currency can be paid with (read per request: the operator may switch them); none when the API fails. */
export async function getPaymentGateways(currency: string, fetchImpl: typeof fetch = fetch): Promise<PaymentGateway[]> {
  try {
    return await apiGet<PaymentGateway[]>(`/api/v1/payments/gateways?currency=${encodeURIComponent(currency)}`, fetchImpl);
  } catch {
    return [];
  }
}
