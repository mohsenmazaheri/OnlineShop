"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import { FormAlert, FormField, SubmitButton } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import type { ErrorTexts } from "@/lib/account/problems";
import { tagsRequest } from "@/lib/admin/analytics";
import { refreshStorefront } from "@/lib/admin/refresh";
import type { MarketingTags } from "@/lib/analytics/tags";
import type { Dictionary } from "@/lib/i18n/dictionaries";

type Texts = Dictionary["admin"];

/**
 * The marketing tags (GTM, GA4, Meta Pixel, Matomo): ids only, empty = off. The storefront loads them after the
 * visitor's consent where the shop asks for it, and its CSP allows only their hosts.
 */
export function MarketingTagsForm({ locale, texts, tags }: { locale: string; texts: Texts; tags: MarketingTags }) {
  const router = useRouter();
  const { busy, submit, formError, fieldError } = useApiForm({ ...texts.errors, ...texts.settingsErrors } as ErrorTexts);
  const [saved, setSaved] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    const result = await submit("/api/v1/admin/settings/tags", tagsRequest(new FormData(event.currentTarget)), "PUT");
    if (result.ok) {
      setSaved(true);
      await refreshStorefront(locale, ["store"]);
      router.refresh();
    }
  }

  const field = (name: keyof MarketingTags, label: string, placeholder: string) => (
    <FormField name={name} label={label} defaultValue={tags[name] ?? ""} placeholder={placeholder} dir="ltr" autoComplete="off" error={fieldError(name)} />
  );

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-3" noValidate>
      <p className="text-sm text-muted">{texts.settingsTagsHint}</p>
      {field("gtmId", texts.settingsTagGtm, "GTM-XXXXXXX")}
      {field("ga4Id", texts.settingsTagGa4, "G-XXXXXXXXXX")}
      {field("metaPixelId", texts.settingsTagPixel, "123456789012345")}
      {field("matomoUrl", texts.settingsTagMatomoUrl, "https://stats.example.com/")}
      {field("matomoSiteId", texts.settingsTagMatomoSite, "1")}
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}
      <div>
        <SubmitButton busy={busy} label={texts.save} busyLabel="…" />
      </div>
    </form>
  );
}
