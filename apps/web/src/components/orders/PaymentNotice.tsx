import { FormAlert } from "@/components/account/FormParts";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import type { PaymentOutcome } from "@/lib/payments/client";

type Props = { outcome: PaymentOutcome | null; texts: Pick<Dictionary["orders"], "paymentNotice"> };

/** What happened at the gateway, shown once on the order page the customer comes back to. */
export function PaymentNotice({ outcome, texts }: Props) {
  if (!outcome) return null;
  const message = texts.paymentNotice[outcome];
  if (outcome === "paid") return <FormAlert kind="success">{message}</FormAlert>;
  if (outcome === "failed") return <FormAlert kind="error">{message}</FormAlert>;
  return (
    <p role="status" className="rounded-xl border border-border bg-surface px-3 py-2 text-sm">
      {message}
    </p>
  );
}
