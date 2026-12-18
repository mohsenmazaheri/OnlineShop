import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { FeedSettings } from "@/components/admin/FeedSettings";
import { requirePermission } from "@/lib/admin/access";
import { languageNames } from "@/lib/admin/language-names";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getFeedsAdmin } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/feeds">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.feedsTitle);
}

/** Product feeds for Google, Meta, Torob and Emalls (permission settings.manage). */
async function Feeds({ locale, texts }: { locale: Locale; texts: Dictionary["admin"] }) {
  const user = await requirePermission(locale, "settings.manage", `/${locale}/admin/feeds`);
  const feeds = await getFeedsAdmin();
  return (
    <AdminShell locale={locale} texts={texts} current="feeds" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.feedsIntro}</p>
      <AdminCard title={texts.feedsTitle} id="feeds">
        {feeds ? <FeedSettings locale={locale} texts={texts} feeds={feeds} languages={languageNames([...new Set(feeds.flatMap((f) => f.addresses.map((a) => a.locale ?? "")))].filter(Boolean))} /> : <FormAlert kind="error">{texts.settingsFailed}</FormAlert>}
      </AdminCard>
    </AdminShell>
  );
}

export default async function FeedsPage({ params }: PageProps<"/[locale]/admin/feeds">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Feeds locale={locale} texts={dict.admin} />
    </Suspense>
  );
}
