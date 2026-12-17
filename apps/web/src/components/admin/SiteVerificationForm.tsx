"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, FormField, SubmitButton } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import type { ErrorTexts } from "@/lib/account/problems";
import { refreshStorefront } from "@/lib/admin/refresh";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { verificationRequest, type SiteVerification } from "@/lib/seo/verification";

type Texts = Dictionary["admin"];

/** Google Search Console and Bing Webmaster Tools codes (or their whole meta tags); every storefront page carries them. */
export function SiteVerificationForm({ locale, texts, codes }: { locale: string; texts: Texts; codes: SiteVerification }) {
  const router = useRouter();
  const { busy, submit, formError, fieldError } = useApiForm({ ...texts.errors, ...texts.settingsErrors } as ErrorTexts);
  const [saved, setSaved] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    const result = await submit("/api/v1/admin/settings/verification", verificationRequest(new FormData(event.currentTarget)), "PUT");
    if (result.ok) {
      setSaved(true);
      await refreshStorefront(locale, ["store"]);
      router.refresh();
    }
  }

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-3" noValidate>
      <p className="text-sm text-muted">{texts.settingsVerificationHint}</p>
      <FormField name="google" label={texts.settingsVerificationGoogle} defaultValue={codes.google ?? ""} dir="ltr" autoComplete="off" error={fieldError("google")} />
      <FormField name="bing" label={texts.settingsVerificationBing} defaultValue={codes.bing ?? ""} dir="ltr" autoComplete="off" error={fieldError("bing")} />
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}
      <div>
        <SubmitButton busy={busy} label={texts.save} busyLabel="…" />
      </div>
    </form>
  );
}
