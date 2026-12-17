"use client";

import { useState, type FormEvent } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { trackEvent } from "@/lib/analytics/events";
import { followPaymentRedirect, gatewayLabel, type PaymentGateway, type PaymentRedirect } from "@/lib/payments/client";

type Props = {
  locale: string;
  /** The customer's endpoint, or a guest's with the order's key ({@link paymentEndpoint}). */
  endpoint: `/api/v1/${string}`;
  gateways: PaymentGateway[];
  texts: Pick<Dictionary["orders"], "payTitle" | "payChoose" | "payNow" | "payGoing" | "gateways">;
  errors: ErrorTexts;
  /** The order's amount, for the shop's add_payment_info event. */
  order?: { total: number; currency: string };
};

/**
 * Pay an order online: choose a gateway (when there are several) and go there. The shop answers where the browser
 * goes (an address, or a form some banks want posted); the customer comes back to the order page.
 */
export function PayButton({ locale, endpoint, gateways, texts, errors, order }: Props) {
  const { busy, submit, formError } = useApiForm(errors);
  const [gateway, setGateway] = useState(gateways[0]?.key ?? "");
  const [leaving, setLeaving] = useState(false);
  if (gateways.length === 0) return null;
  const names = texts.gateways as Record<string, string>;

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (order) trackEvent({ event: "add_payment_info", ecommerce: { currency: order.currency, value: order.total, items: [], payment_type: gateway } });
    const result = await submit<PaymentRedirect>(endpoint, { gateway, locale });
    if (result.ok && followPaymentRedirect(result.data)) setLeaving(true);
  }

  return (
    <form method="post" onSubmit={onSubmit} aria-labelledby="pay-title" className="flex flex-col gap-3 rounded-2xl border border-border bg-surface p-4">
      <h2 id="pay-title" className="font-bold">
        {texts.payTitle}
      </h2>
      {gateways.length > 1 && (
        <fieldset className="flex flex-col gap-2">
          <legend className="mb-1 text-sm text-muted">{texts.payChoose}</legend>
          {gateways.map((g) => (
            <label key={g.key} className="flex items-center gap-2 text-sm">
              <input type="radio" name="gateway" value={g.key} checked={gateway === g.key} onChange={() => setGateway(g.key)} />
              {gatewayLabel(g, names)}
            </label>
          ))}
        </fieldset>
      )}
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <div>
        <Button type="submit" disabled={busy || leaving}>
          {leaving ? texts.payGoing : gateways.length === 1 ? `${texts.payNow} (${gatewayLabel(gateways[0], names)})` : texts.payNow}
        </Button>
      </div>
    </form>
  );
}
