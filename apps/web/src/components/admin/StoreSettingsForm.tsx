"use client";

import { useRouter } from "next/navigation";
import { useState, type FormEvent, type ReactNode } from "react";
import { FormAlert, FormField, SelectField, SubmitButton } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { providerNames } from "@/components/account/ExternalLoginButtons";
import type { ErrorTexts } from "@/lib/account/problems";
import { refreshStorefront } from "@/lib/admin/refresh";
import { gatewayField, loginField, settingsRequest, type StoreSettingsAdmin } from "@/lib/admin/settings";
import type { Dictionary } from "@/lib/i18n/dictionaries";

type Texts = Dictionary["admin"];

function Section({ title, hint, children }: { title: string; hint?: string; children: ReactNode }) {
  return (
    <fieldset className="flex flex-col gap-3 rounded-2xl border border-border p-4">
      <legend className="px-1 text-sm font-bold">{title}</legend>
      {hint && <p className="text-xs text-muted">{hint}</p>}
      {children}
    </fieldset>
  );
}

/** A switch the admin can turn off; one the deployment does not offer is shown disabled with the reason. */
function Switch({ name, label, on, available = true, note }: { name: string; label: string; on: boolean; available?: boolean; note: string }) {
  const id = `switch-${name}`;
  return (
    <div className="flex flex-col">
      <label htmlFor={id} className="flex min-h-11 items-center gap-3 text-sm aria-disabled:text-muted" aria-disabled={!available || undefined}>
        <input id={id} type="checkbox" name={name} defaultChecked={available && on} disabled={!available} className="h-5 w-5 accent-[var(--color-primary)]" />
        {label}
      </label>
      {!available && <p className="ms-8 text-xs text-muted">{note}</p>}
    </div>
  );
}

/**
 * The shop's settings: name and contact details, time zone, sign-in methods, payment gateways and SMS. Switches can
 * only turn off what the deployment configured (keys stay outside the database); the storefront follows at once.
 */
export function StoreSettingsForm({ locale, texts, settings, timeZones }: { locale: string; texts: Texts; settings: StoreSettingsAdmin; timeZones: readonly string[] }) {
  const router = useRouter();
  const { busy, submit, formError, fieldError } = useApiForm({ ...texts.errors, ...texts.settingsErrors } as ErrorTexts);
  const [saved, setSaved] = useState(false);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setSaved(false);
    const result = await submit("/api/v1/admin/settings", settingsRequest(new FormData(event.currentTarget), settings), "PUT");
    if (result.ok) {
      setSaved(true);
      await refreshStorefront(locale, ["store"]);
      router.refresh();
    }
  }

  const off = texts.settingsNotConfigured;
  return (
    <form method="post" onSubmit={onSubmit} noValidate className="flex flex-col gap-5">
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      {saved && <FormAlert kind="success">{texts.saved}</FormAlert>}

      <Section title={texts.settingsStore} hint={texts.settingsStoreHint}>
        <FormField label={texts.settingsName} name="name" maxLength={100} defaultValue={settings.name ?? ""} placeholder={settings.configuredName} error={fieldError("name")} />
        <div className="grid gap-3 md:grid-cols-2">
          <FormField
            label={texts.settingsEmail}
            name="contactEmail"
            type="email"
            dir="ltr"
            maxLength={256}
            defaultValue={settings.contactEmail ?? ""}
            error={fieldError("contactEmail")}
          />
          <FormField
            label={texts.settingsPhone}
            name="contactPhone"
            type="tel"
            dir="ltr"
            maxLength={32}
            defaultValue={settings.contactPhone ?? ""}
            error={fieldError("contactPhone")}
          />
        </div>
        <div className="flex flex-col gap-1">
          <label htmlFor="field-address" className="text-sm font-medium">
            {texts.settingsAddress}
          </label>
          <textarea
            id="field-address"
            name="address"
            rows={3}
            maxLength={500}
            defaultValue={settings.address ?? ""}
            aria-invalid={fieldError("address") ? true : undefined}
            className="rounded-xl border border-border bg-surface p-3 text-base outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
          />
          {fieldError("address") && <p className="text-sm text-red-600 dark:text-red-400">{fieldError("address")}</p>}
        </div>
      </Section>

      <Section title={texts.settingsAlerts} hint={texts.settingsAlertsHint}>
        <Switch name="orderAlerts" label={texts.settingsOrderAlerts} on={settings.orderAlerts} note={off} />
      </Section>

      <Section title={texts.settingsTime} hint={texts.settingsTimeHint}>
        <SelectField
          label={texts.settingsTimeZone}
          name="timeZone"
          dir="ltr"
          defaultValue={settings.timeZone ?? ""}
          options={[{ value: "", label: "UTC" }, ...timeZones.map((z) => ({ value: z, label: z.replaceAll("_", " ") }))]}
          error={fieldError("timeZone")}
        />
      </Section>

      <Section title={texts.settingsSignIn} hint={texts.settingsSignInHint}>
        <Switch name="emailSignUp" label={texts.settingsEmailSignUp} on={settings.emailSignUp.on} available={settings.emailSignUp.available} note={off} />
        <Switch name="phoneSignUp" label={texts.settingsPhoneSignUp} on={settings.phoneSignUp.on} available={settings.phoneSignUp.available} note={texts.settingsNeedsSms} />
        <Switch name="guestCheckout" label={texts.settingsGuestCheckout} on={settings.guestCheckout.on} available={settings.guestCheckout.available} note={off} />
        {settings.logins.map((l) => (
          <Switch key={l.key} name={loginField(l.key)} label={texts.settingsLoginWith.replace("{provider}", providerNames[l.key] ?? l.name)} on={l.on} note={off} />
        ))}
        {settings.logins.length === 0 && <p className="text-xs text-muted">{texts.settingsNoLogins}</p>}
      </Section>

      <Section title={texts.settingsPayments} hint={texts.settingsPaymentsHint}>
        {settings.gateways.map((g) => (
          <Switch key={g.key} name={gatewayField(g.key)} label={g.name} on={g.on} note={off} />
        ))}
        {settings.gateways.length === 0 && <p className="text-xs text-muted">{texts.settingsNoGateways}</p>}
      </Section>

      <Section title={texts.settingsSms} hint={texts.settingsSmsHint}>
        <Switch name="sms" label={texts.settingsSmsOn} on={settings.sms.on} available={settings.sms.available} note={off} />
      </Section>

      <Section title={texts.settingsPrivacy} hint={texts.settingsPrivacyHint}>
        <Switch name="cookieConsent" label={texts.settingsCookieConsent} on={settings.cookieConsent} note={off} />
      </Section>

      <div>
        <SubmitButton busy={busy} label={texts.save} busyLabel="…" />
      </div>
    </form>
  );
}
