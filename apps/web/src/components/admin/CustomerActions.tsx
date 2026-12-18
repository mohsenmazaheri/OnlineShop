"use client";

import { useRouter } from "next/navigation";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";

/** Suspends a customer account (after a confirmation) or lets it sign in again; the page reloads with the new state. */
export function CustomerSuspendButton({ id, suspend, label, confirmText, errors }: {
  id: string;
  suspend: boolean;
  label: string;
  confirmText: string;
  errors: ErrorTexts;
}) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm(errors);

  async function run() {
    if (suspend && !window.confirm(confirmText)) return;
    const action = suspend ? "suspend" : "reactivate";
    if ((await submit(`/api/v1/admin/customers/${encodeURIComponent(id)}/${action}`, undefined)).ok) router.refresh();
  }

  return (
    <div className="flex flex-col items-start gap-1">
      <Button variant={suspend ? "danger" : "secondary"} size="sm" onClick={run} disabled={busy} aria-busy={busy}>
        {label}
      </Button>
      {formError && (
        <p role="alert" className="text-sm text-red-600 dark:text-red-400">
          {formError}
        </p>
      )}
    </div>
  );
}
