"use client";

import { useRouter } from "next/navigation";
import { type FormEvent } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";

type Props = {
  /** The customer's, a guest's (with the order's key) or the staff endpoint. */
  endpoint: `/api/v1/${string}`;
  label: string;
  send: string;
  errors: ErrorTexts;
};

/** Writes a message on the order; the page reloads with it in the conversation. */
export function OrderMessageForm({ endpoint, label, send, errors }: Props) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm(errors);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const text = String(new FormData(form).get("text") ?? "").trim();
    if (!(await submit(endpoint, { text })).ok) return;
    form.reset();
    router.refresh();
  }

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-2" noValidate>
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <label htmlFor="order-message" className="text-sm font-medium">
        {label}
      </label>
      <textarea
        id="order-message"
        name="text"
        required
        maxLength={1000}
        rows={3}
        className="rounded-xl border border-border bg-surface px-3 py-2 text-base outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
      />
      <div>
        <Button type="submit" disabled={busy} aria-busy={busy}>
          {send}
        </Button>
      </div>
    </form>
  );
}
