"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, FormField } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { components } from "@/lib/api/schema";
import type { Dictionary } from "@/lib/i18n/dictionaries";

type Props = {
  values: readonly components["schemas"]["AssistantTextView"][];
  /** Each language by its own name, made on the server (`languageNames`): browsers do not know every name. */
  names: Readonly<Record<string, string>>;
  texts: Dictionary["admin"]["assistant"];
  errors: Dictionary["assistant"]["errors"];
};

/** The greeting and the shop's own facts for the assistant, one block per language. */
export function AssistantTexts({ values, names, texts, errors }: Props) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm(errors);
  const [saved, setSaved] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    const data = new FormData(event.currentTarget);
    const value = (key: string) => String(data.get(key) ?? "").trim();
    const body = { texts: values.map(({ locale }) => ({ locale, greeting: value(`greeting-${locale}`), knowledge: value(`knowledge-${locale}`) })) };
    if (!(await submit("/api/v1/admin/assistant/texts", body, "PUT")).ok) return;
    setSaved(true);
    router.refresh();
  }

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-4" noValidate>
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}
      {values.map(({ locale, greeting, knowledge }) => (
        <fieldset key={locale} className="flex flex-col gap-3 rounded-xl border border-border p-3">
          <legend className="px-1 text-sm font-bold">{names[locale] ?? locale}</legend>
          <FormField id={`greeting-${locale}`} label={texts.greeting} name={`greeting-${locale}`} defaultValue={greeting} maxLength={300} dir="auto" />
          <div className="flex flex-col gap-1">
            <label htmlFor={`knowledge-${locale}`} className="text-sm font-medium">
              {texts.knowledge}
            </label>
            <textarea
              id={`knowledge-${locale}`}
              name={`knowledge-${locale}`}
              dir="auto"
              rows={5}
              maxLength={3000}
              defaultValue={knowledge}
              className="rounded-xl border border-border bg-surface px-3 py-2 text-base outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
            />
          </div>
        </fieldset>
      ))}
      <Button type="submit" className="self-start" disabled={busy} aria-busy={busy}>
        {texts.save}
      </Button>
    </form>
  );
}
