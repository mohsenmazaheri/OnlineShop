"use client";

import { useState } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";

type Props = {
  /** The API endpoint that uses the link's token. */
  endpoint: "/api/v1/newsletter/confirm" | "/api/v1/newsletter/unsubscribe" | "/api/v1/alerts/unsubscribe";
  token: string;
  button: string;
  done: string;
  errors: ErrorTexts;
};

/**
 * One button for the link of an email (confirm the newsletter, stop emails). Nothing happens on opening the page:
 * mail scanners that open links must not confirm or unsubscribe anybody.
 */
export function TokenAction({ endpoint, token, button, done, errors }: Props) {
  const { busy, submit, formError } = useApiForm(errors);
  const [finished, setFinished] = useState(false);

  async function run() {
    if ((await submit(endpoint, { token })).ok) setFinished(true);
  }

  if (finished) return <FormAlert kind="success">{done}</FormAlert>;
  return (
    <div className="flex flex-col gap-3">
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <div>
        <Button size="lg" onClick={run} disabled={busy} aria-busy={busy}>
          {button}
        </Button>
      </div>
    </div>
  );
}
