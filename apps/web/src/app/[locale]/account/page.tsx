import Link from "next/link";
import { redirect } from "next/navigation";
import { Suspense } from "react";
import { LogoutButton, ResendConfirmationButton } from "@/components/account/AccountActions";
import { AccountNav } from "@/components/account/AccountNav";
import { AuthCard, FormAlert } from "@/components/account/FormParts";
import { providerNames } from "@/components/account/ExternalLoginButtons";
import { LinkedAccounts } from "@/components/account/LinkedAccounts";
import { PhoneCodeForm } from "@/components/account/PhoneCodeForm";
import { ChangePasswordForm, ProfileForm } from "@/components/account/ProfileForms";
import { PushNotifications } from "@/components/account/PushNotifications";
import { PreferenceSwitch } from "@/components/messages/PreferenceSwitch";
import { StaffInvitations } from "@/components/account/StaffInvitations";
import { TwoFactorSettings } from "@/components/account/TwoFactorSettings";
import { languageNames } from "@/lib/admin/language-names";
import { format } from "@/lib/account/digits";
import { accountMetadata, firstParam, routeLocale } from "@/lib/account/page-helpers";
import { messageFor } from "@/lib/account/problems";
import { getCurrentUser, getExternalLogins, getMyAlerts, getMyNewsletter, getMyStaffInvitations, getTwoFactorStatus } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";
import { loadStore } from "@/lib/store/load";

export async function generateMetadata({ params }: PageProps<"/[locale]/account">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.account.accountTitle);
}

type Search = Promise<Record<string, string | string[] | undefined>>;

type SummaryProps = { locale: Locale; texts: Dictionary["account"]; adminTexts: Dictionary["admin"]; messages: Dictionary["messages"]; searchParams: Search };

/** Staff invitations, profile, email confirmation, phone, password, two-step sign-in, linked providers, sign out. */
async function AccountSummary({ locale, texts, adminTexts, messages, searchParams }: SummaryProps) {
  const [user, store, query, external, twoFactor, invitations, newsletter, alerts] = await Promise.all([
    getCurrentUser(),
    loadStore(),
    searchParams,
    getExternalLogins(),
    getTwoFactorStatus(),
    getMyStaffInvitations(),
    getMyNewsletter(),
    getMyAlerts(),
  ]);
  const linkedProvider = firstParam(query.linked);
  const error = firstParam(query.error);
  // proxy.ts already redirects visitors without a session cookie; this covers expired or invalid sessions.
  if (!user) redirect(`/${locale}/account/login?returnUrl=${encodeURIComponent(`/${locale}/account`)}`);

  return (
    <div className="flex flex-col gap-4">
      {firstParam(query.welcome) === "1" && <FormAlert kind="success">{texts.welcome}</FormAlert>}
      {linkedProvider && (
        <FormAlert kind="success">{format(texts.linkedOk, { provider: providerNames[linkedProvider] ?? linkedProvider })}</FormAlert>
      )}
      {error && <FormAlert kind="error">{messageFor(error, texts.errors)}</FormAlert>}
      <StaffInvitations locale={locale} texts={texts} adminTexts={adminTexts} invitations={invitations ?? []} />
      {user.isStaff && (
        <Link href={`/${locale}/admin`} className="inline-flex h-11 items-center self-start rounded-xl border border-primary px-4 font-medium text-primary hover:bg-primary/5">
          {texts.adminPanel}
        </Link>
      )}
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
        {user.email && (
          <>
            <dt className="text-muted">{texts.email}</dt>
            <dd dir="ltr" className="text-start">{user.email}</dd>
          </>
        )}
        {user.phoneNumber && (
          <>
            <dt className="text-muted">{texts.phone}</dt>
            <dd dir="ltr" className="text-start">{user.phoneNumber}</dd>
          </>
        )}
      </dl>
      {user.email && !user.emailConfirmed && (
        <div className="rounded-xl border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200">
          <p className="mb-1">{texts.emailNotConfirmed}</p>
          <ResendConfirmationButton texts={texts} />
        </div>
      )}
      <section aria-labelledby="profile" className="rounded-xl border border-border p-3">
        <h2 id="profile" className="mb-3 font-semibold">
          {texts.profileTitle}
        </h2>
        <ProfileForm texts={texts} displayName={user.displayName ?? null} preferredLocale={user.preferredLocale ?? null} locales={store.locales} languageNames={languageNames(store.locales)} />
      </section>
      {user.email && newsletter && alerts && (
        <section aria-labelledby="email-preferences" className="rounded-xl border border-border p-3">
          <h2 id="email-preferences" className="mb-2 font-semibold">
            {messages.preferencesTitle}
          </h2>
          <PreferenceSwitch
            kind="newsletter"
            label={messages.preferencesNewsletter}
            on={newsletter.status === "Confirmed"}
            disabled={!user.emailConfirmed && newsletter.status !== "Confirmed"}
            locale={locale}
            errors={texts.errors}
          />
          <PreferenceSwitch
            kind="alerts"
            label={messages.preferencesAlerts}
            on={alerts.on}
            disabled={!user.emailConfirmed && !alerts.on}
            locale={locale}
            errors={texts.errors}
          />
          {!user.emailConfirmed && <p className="text-xs text-muted">{messages.preferencesNeedEmail}</p>}
        </section>
      )}
      <PushNotifications locale={locale} locales={store.locales} texts={texts} />
      {!user.phoneNumber && store.signIn.phoneCode && (
        <section aria-labelledby="add-phone" className="rounded-xl border border-border p-3">
          <h2 id="add-phone" className="mb-3 font-semibold">
            {texts.addPhoneTitle}
          </h2>
          <PhoneCodeForm locale={locale} texts={texts} mode="addPhone" />
        </section>
      )}
      {user.hasPassword && (
        <section aria-labelledby="change-password" className="rounded-xl border border-border p-3">
          <h2 id="change-password" className="mb-3 font-semibold">
            {texts.changePasswordTitle}
          </h2>
          <ChangePasswordForm texts={texts} />
        </section>
      )}
      {twoFactor && <TwoFactorSettings texts={texts} status={twoFactor} />}
      {external && (
        <LinkedAccounts locale={locale} texts={texts} available={external.available} linked={external.linked} />
      )}
      <LogoutButton locale={locale} texts={texts} />
    </div>
  );
}

export default async function AccountPage({ params, searchParams }: PageProps<"/[locale]/account">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <AuthCard title={dict.account.accountTitle}>
      <AccountNav locale={locale} texts={dict.account} current="profile" />
      <Suspense fallback={<p role="status">{dict.account.working}</p>}>
        <AccountSummary locale={locale} texts={dict.account} adminTexts={dict.admin} messages={dict.messages} searchParams={searchParams} />
      </Suspense>
    </AuthCard>
  );
}
