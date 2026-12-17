"use client";

import { useState, type FormEvent } from "react";
import { FormAlert, FormField, SubmitButton } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import type { Dictionary } from "@/lib/i18n/dictionaries";

type Props = {
  locale: string;
  texts: Dictionary["messages"];
  /** The signed-in customer's details, filled in for them. */
  name?: string | null;
  email?: string | null;
};

const textareaClass =
  "min-h-36 rounded-xl border border-border bg-surface px-3 py-2 text-base outline-none focus:border-primary focus:ring-2 focus:ring-primary/30";

/**
 * The contact form: the message is kept for the staff inbox and forwarded to the shop's email; the answer comes by
 * email. A hidden field catches simple bots (the API pretends to accept what fills it).
 */
export function ContactForm({ locale, texts, name, email }: Props) {
  const { busy, submit, formError } = useApiForm(texts.errors);
  const [sent, setSent] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const value = (key: string) => String(new FormData(form).get(key) ?? "").trim();
    const result = await submit("/api/v1/contact", {
      name: value("name"),
      email: value("email"),
      phoneNumber: value("phone") || null,
      subject: value("subject"),
      body: value("body"),
      locale,
      website: value("website") || null,
    });
    if (result.ok) {
      form.reset();
      setSent(true);
    }
  }

  if (sent) return <FormAlert kind="success">{texts.contactSent}</FormAlert>;

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-4" noValidate>
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <FormField label={texts.contactName} name="name" autoComplete="name" required maxLength={200} defaultValue={name ?? ""} />
        <FormField label={texts.contactEmail} name="email" type="email" autoComplete="email" dir="ltr" required maxLength={256} defaultValue={email ?? ""} />
      </div>
      <FormField label={texts.contactPhone} name="phone" type="tel" autoComplete="tel" dir="ltr" hint={texts.contactOptional} maxLength={32} />
      <FormField label={texts.contactSubject} name="subject" required maxLength={200} />
      <div className="flex flex-col gap-1">
        <label htmlFor="field-body" className="text-sm font-medium">
          {texts.contactBody}
        </label>
        <textarea id="field-body" name="body" required minLength={10} maxLength={4000} className={textareaClass} />
      </div>
      {/* Hidden from people (and screen readers); bots that fill every field give themselves away. */}
      <div aria-hidden className="absolute -start-[9999px] h-px w-px overflow-hidden">
        <label htmlFor="field-website">{texts.contactWebsite}</label>
        <input id="field-website" name="website" type="text" tabIndex={-1} autoComplete="off" />
      </div>
      <div>
        <SubmitButton busy={busy} label={texts.contactSend} busyLabel={texts.sending} />
      </div>
    </form>
  );
}
