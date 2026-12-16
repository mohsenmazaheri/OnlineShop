import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { StoreSettingsForm } from "@/components/admin/StoreSettingsForm";
import { TrustBadgesEditor } from "@/components/admin/TrustBadgesEditor";
import { MarketingTagsForm } from "@/components/admin/MarketingTagsForm";
import { SiteVerificationForm } from "@/components/admin/SiteVerificationForm";
import { requirePermission } from "@/lib/admin/access";
import { runtimeTimeZones, timeZoneChoices } from "@/lib/admin/settings";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getMarketingTagsAdmin, getSiteVerificationAdmin, getStoreSettingsAdmin, getTrustBadgesAdmin } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/settings">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.settingsTitle);
}

/** The shop's own settings (permission settings.manage). */
async function Settings({ locale, texts }: { locale: Locale; texts: Dictionary["admin"] }) {
  const user = await requirePermission(locale, "settings.manage", `/${locale}/admin/settings`);
  const [settings, badges, tags, verification] = await Promise.all([
    getStoreSettingsAdmin(),
    getTrustBadgesAdmin(),
    getMarketingTagsAdmin(),
    getSiteVerificationAdmin(),
  ]);

  return (
    <AdminShell locale={locale} texts={texts} current="settings" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.settingsIntro}</p>
      <AdminCard title={texts.settingsTitle} id="settings-form">
        {settings ? (
          <StoreSettingsForm locale={locale} texts={texts} settings={settings} timeZones={timeZoneChoices(runtimeTimeZones(), settings.timeZone)} />
        ) : (
          <FormAlert kind="error">{texts.settingsFailed}</FormAlert>
        )}
      </AdminCard>
      <AdminCard title={texts.settingsTags} id="marketing-tags">
        {tags ? <MarketingTagsForm locale={locale} texts={texts} tags={tags} /> : <FormAlert kind="error">{texts.settingsFailed}</FormAlert>}
      </AdminCard>
      <AdminCard title={texts.settingsVerification} id="site-verification">
        {verification ? (
          <SiteVerificationForm locale={locale} texts={texts} codes={verification} />
        ) : (
          <FormAlert kind="error">{texts.settingsFailed}</FormAlert>
        )}
      </AdminCard>
      <AdminCard title={texts.settingsBadges} id="trust-badges">
        {badges ? <TrustBadgesEditor locale={locale} texts={texts} badges={badges} /> : <FormAlert kind="error">{texts.settingsFailed}</FormAlert>}
      </AdminCard>
    </AdminShell>
  );
}

export default async function SettingsPage({ params }: PageProps<"/[locale]/admin/settings">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Settings locale={locale} texts={dict.admin} />
    </Suspense>
  );
}
