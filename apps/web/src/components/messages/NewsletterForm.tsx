"use client";

import { useState, type FormEvent } from "react";
import { useApiForm } from "@/components/account/useApiForm";
import type { Dictionary } from "@/lib/i18n/dictionaries";

type Props = {
  locale: string;
  texts: Dictionary["messages"];
  /** Where the sign-up came from, kept with the address ("footer"). */
  source?: string;
};

/**
 * Newsletter sign-up (double opt-in): the address only gets a confirmation link; the same answer whether it was new or
 * already on the list, so the form tells nobody who subscribed. Drawn for the dark footer.
 */
export function NewsletterForm({ locale, texts, source = "footer" }: Props) {
  const { busy, submit, formError: error } = useApiForm(texts.errors);
  const [sent, setSent] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const email = String(new FormData(event.currentTarget).get("email") ?? "").trim();
    if ((await submit("/api/v1/newsletter", { email, locale, source })).ok) setSent(true);
  }

  return (
    <section aria-labelledby="newsletter-title" className="flex max-w-sm flex-col gap-2">
      <h2 id="newsletter-title" className="font-bold text-white">
        {texts.newsletterTitle}
      </h2>
      <p>{texts.newsletterText}</p>
      {sent ? (
        <p role="status" className="rounded-xl bg-white/10 px-3 py-2">
          {texts.newsletterSent}
        </p>
      ) : (
        <form method="post" onSubmit={onSubmit} className="flex gap-2" noValidate>
          <label htmlFor="newsletter-email" className="sr-only">
            {texts.newsletterEmail}
          </label>
          <input
            id="newsletter-email"
            name="email"
            type="email"
            required
            autoComplete="email"
            dir="ltr"
            placeholder={texts.newsletterEmail}
            aria-invalid={error ? true : undefined}
            aria-describedby={error ? "newsletter-error" : undefined}
            className="h-11 min-w-0 flex-1 rounded-xl border border-inverse-border bg-transparent px-3 text-inverse-foreground placeholder:text-inverse-foreground/70 focus:border-white focus:outline-none"
          />
          <button type="submit" disabled={busy} className="h-11 shrink-0 rounded-xl bg-white px-4 font-semibold text-inverse disabled:opacity-60">
            {texts.newsletterSubmit}
          </button>
        </form>
      )}
      {error && (
        <p id="newsletter-error" role="alert" className="text-sm text-red-300">
          {error}
        </p>
      )}
    </section>
  );
}
