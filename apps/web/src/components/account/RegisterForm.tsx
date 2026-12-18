"use client";

import Link from "next/link";
import { useState, type FormEvent } from "react";
import { PASSWORD_MIN_LENGTH } from "@/lib/account/password";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { fillText } from "@/lib/i18n/fill";
import { FormAlert, FormField, SubmitButton } from "./FormParts";
import { PasswordField } from "./PasswordField";
import { useApiForm } from "./useApiForm";

type Props = { locale: string; texts: Dictionary["account"] };

/**
 * Email + password sign-up. (Mobile numbers sign up by SMS code: see PhoneCodeForm.) The answer is the same whether or
 * not the address already has an account, so the form only says "check your inbox"; signing in comes after the link.
 */
export function RegisterForm({ locale, texts }: Props) {
  const { busy, submit, formError, fieldError } = useApiForm(texts.errors);
  const [sentTo, setSentTo] = useState<string | null>(null);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    const displayName = String(form.get("displayName") ?? "").trim();
    const email = String(form.get("email") ?? "").trim();
    const result = await submit("/api/v1/account/register", {
      email,
      password: String(form.get("password") ?? ""),
      displayName: displayName.length > 0 ? displayName : null,
      locale,
    });
    if (result.ok) setSentTo(email);
  }

  if (sentTo !== null) {
    return (
      <div className="flex flex-col gap-4">
        <FormAlert kind="success">{fillText(texts.registerSent, { email: sentTo }, locale)}</FormAlert>
        <Link href={`/${locale}/account/login`} className="text-primary underline">
          {texts.submitLogin}
        </Link>
      </div>
    );
  }

  return (
    <form method="post" onSubmit={onSubmit} noValidate className="flex flex-col gap-4">
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <FormField label={texts.displayName} name="displayName" autoComplete="name" maxLength={100} error={fieldError("displayName")} />
      <FormField label={texts.email} name="email" type="email" autoComplete="email" dir="ltr" required error={fieldError("email")} />
      <PasswordField
        label={texts.password}
        name="password"
        autoComplete="new-password"
        required
        minLength={PASSWORD_MIN_LENGTH}
        hint={texts.passwordHint}
        error={fieldError("password")}
        showLabel={texts.showPassword}
        hideLabel={texts.hidePassword}
      />
      <SubmitButton busy={busy} label={texts.submitRegister} busyLabel={texts.working} />
      <p className="text-sm">
        {texts.haveAccount}{" "}
        <Link href={`/${locale}/account/login`} className="text-primary underline">
          {texts.submitLogin}
        </Link>
      </p>
    </form>
  );
}
