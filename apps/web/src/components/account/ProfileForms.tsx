"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent } from "react";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { FormAlert, FormField, SelectField, SubmitButton } from "./FormParts";
import { PasswordField } from "./PasswordField";
import { useApiForm } from "./useApiForm";

type Texts = Dictionary["account"];

type ProfileProps = {
  texts: Texts;
  displayName: string | null;
  preferredLocale: string | null;
  /** Languages the shop offers (the language picker shows only these). */
  locales: readonly string[];
  /**
   * Each language by its own name, computed on the server: Intl gives other names in some browsers (Armenian), which
   * would not match the server-rendered options.
   */
  languageNames: Record<string, string>;
};

/** Display name and the language of emails/SMS. */
export function ProfileForm({ texts, displayName, preferredLocale, locales, languageNames }: ProfileProps) {
  const router = useRouter();
  const { busy, submit, formError, fieldError } = useApiForm(texts.errors);
  const [saved, setSaved] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    const form = new FormData(event.currentTarget);
    const result = await submit(
      "/api/v1/account/profile",
      { displayName: String(form.get("displayName") ?? ""), preferredLocale: String(form.get("preferredLocale") ?? "") },
      "PUT",
    );
    if (result.ok) {
      setSaved(true);
      router.refresh();
    }
  }

  return (
    <form method="post" onSubmit={onSubmit} noValidate className="flex flex-col gap-3">
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}
      <FormField label={texts.displayName} name="displayName" autoComplete="name" maxLength={100} defaultValue={displayName ?? ""} error={fieldError("displayName")} />
      <SelectField
        label={texts.preferredLanguage}
        name="preferredLocale"
        defaultValue={preferredLocale && locales.includes(preferredLocale) ? preferredLocale : locales[0]}
        options={locales.map((l) => ({ value: l, label: languageNames[l] ?? l }))}
        error={fieldError("preferredLocale")}
      />
      <SubmitButton busy={busy} label={texts.save} busyLabel={texts.working} />
    </form>
  );
}

/** Current password + new password; other devices are signed out by the API. */
export function ChangePasswordForm({ texts }: { texts: Texts }) {
  const { busy, submit, formError, fieldError } = useApiForm(texts.errors);
  const [done, setDone] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setDone(false);
    const formElement = event.currentTarget;
    const form = new FormData(formElement);
    const result = await submit("/api/v1/account/change-password", {
      currentPassword: String(form.get("currentPassword") ?? ""),
      newPassword: String(form.get("newPassword") ?? ""),
    });
    if (result.ok) {
      setDone(true);
      formElement.reset();
    }
  }

  return (
    <form method="post" onSubmit={onSubmit} noValidate className="flex flex-col gap-3">
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      {done && <FormAlert kind="success">{texts.passwordChanged}</FormAlert>}
      <PasswordField label={texts.currentPassword} name="currentPassword" autoComplete="current-password" required error={fieldError("currentPassword")} showLabel={texts.showPassword} hideLabel={texts.hidePassword} />
      <PasswordField
        label={texts.newPassword}
        name="newPassword"
        autoComplete="new-password"
        required
        hint={texts.passwordHint}
        error={fieldError("newPassword")}
        showLabel={texts.showPassword}
        hideLabel={texts.hidePassword}
      />
      <SubmitButton busy={busy} label={texts.changePassword} busyLabel={texts.working} />
    </form>
  );
}
