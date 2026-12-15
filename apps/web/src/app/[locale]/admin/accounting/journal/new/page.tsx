import Link from "next/link";
import { Suspense } from "react";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { EntryEditor } from "@/components/admin/accounting/EntryEditor";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAccountingSettings, getLedgerAccounts } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/journal/new">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.entryNew);
}

/** A new draft entry (accounting.manage). */
async function NewEntry({ locale, texts }: { locale: Locale; texts: Dictionary["admin"] }) {
  const user = await requirePermission(locale, "accounting.manage", `/${locale}/admin/accounting/journal/new`);
  const [accounts, settings] = await Promise.all([getLedgerAccounts(), getAccountingSettings()]);
  return (
    <AdminShell locale={locale} texts={texts} current="journal" permissions={user.permissions}>
      <Link href={`/${locale}/admin/accounting/journal`} className="text-sm text-primary hover:underline">
        {texts.backToJournal}
      </Link>
      <AdminCard title={texts.entryNew} id="entry">
        <EntryEditor locale={locale} texts={texts} accounts={(accounts ?? []).filter((a) => a.isPostable && a.isActive)} currency={settings?.currency ?? ""} />
      </AdminCard>
    </AdminShell>
  );
}

export default async function NewEntryPage({ params }: PageProps<"/[locale]/admin/accounting/journal/new">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <NewEntry locale={locale} texts={dict.admin} />
    </Suspense>
  );
}
