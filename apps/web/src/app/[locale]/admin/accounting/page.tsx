import Link from "next/link";
import { Suspense } from "react";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { AccountingLockForm, AccountsEditor } from "@/components/admin/accounting/AccountsEditor";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAccountingSettings, getLedgerAccounts } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.accountsTitle);
}

/** The chart of accounts with balances (accounting.view; changes need accounting.manage) and the closed period. */
async function Accounts({ locale, texts }: { locale: Locale; texts: Dictionary["admin"] }) {
  const user = await requirePermission(locale, "accounting.view", `/${locale}/admin/accounting`);
  const [accounts, settings] = await Promise.all([getLedgerAccounts(), getAccountingSettings()]);
  const canManage = user.permissions.includes("accounting.manage");
  const currency = settings?.currency ?? "";

  return (
    <AdminShell locale={locale} texts={texts} current="accounting" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.accountsIntro}</p>
      <p className="flex flex-wrap gap-4 text-sm">
        <Link href={`/${locale}/admin/accounting/journal`} className="text-primary hover:underline">
          {texts.journalTitle}
        </Link>
        <Link href={`/${locale}/admin/accounting/trial-balance`} className="text-primary hover:underline">
          {texts.trialTitle}
        </Link>
      </p>
      <AdminCard title={texts.accountsTitle} id="accounts">
        <AccountsEditor locale={locale} texts={texts} accounts={accounts ?? []} currency={currency} canManage={canManage} />
      </AdminCard>
      <AdminCard title={texts.lockTitle} id="lock">
        {canManage ? (
          <AccountingLockForm texts={texts} lockedUntil={settings?.lockedUntil ?? null} automaticFrom={settings?.automaticFrom ?? null} />
        ) : (
          <p className="text-sm">{settings?.lockedUntil ?? texts.lockNone}</p>
        )}
      </AdminCard>
    </AdminShell>
  );
}

export default async function AccountingPage({ params }: PageProps<"/[locale]/admin/accounting">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Accounts locale={locale} texts={dict.admin} />
    </Suspense>
  );
}
