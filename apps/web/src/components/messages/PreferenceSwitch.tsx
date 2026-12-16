"use client";

import { useState } from "react";
import { sendJson } from "@/lib/account/client";
import { problemMessage, type ErrorTexts } from "@/lib/account/problems";

type Props = {
  /** Which choice: the newsletter or the wishlist alerts of the signed-in customer. */
  kind: "newsletter" | "alerts";
  label: string;
  on: boolean;
  /** Without a confirmed email the switch is shown off and cannot be turned on. */
  disabled?: boolean;
  locale: string;
  errors: ErrorTexts;
};

/** A checkbox saved at once (PUT), showing the answer of the API. */
export function PreferenceSwitch({ kind, label, on, disabled = false, locale, errors }: Props) {
  const [checked, setChecked] = useState(on);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const id = `preference-${kind}`;

  async function change(next: boolean) {
    setBusy(true);
    setError(null);
    const result =
      kind === "newsletter"
        ? await sendJson<{ status: string | null }>("PUT", "/api/v1/account/newsletter", { subscribed: next, locale })
        : await sendJson<{ on: boolean }>("PUT", "/api/v1/account/alerts", { on: next, locale });
    setBusy(false);
    if (!result.ok) {
      setError(problemMessage(result.problem, errors));
      return;
    }
    setChecked("on" in result.data ? result.data.on : result.data.status === "Confirmed");
  }

  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="flex min-h-11 cursor-pointer items-center gap-3 text-sm has-[:disabled]:cursor-not-allowed has-[:disabled]:opacity-60">
        <input
          id={id}
          type="checkbox"
          checked={checked}
          disabled={disabled || busy}
          onChange={(event) => change(event.target.checked)}
          aria-describedby={error ? `${id}-error` : undefined}
          className="h-5 w-5 shrink-0 accent-primary"
        />
        <span>{label}</span>
      </label>
      {error && (
        <p id={`${id}-error`} role="alert" className="text-sm text-red-600 dark:text-red-400">
          {error}
        </p>
      )}
    </div>
  );
}
