import Link from "next/link";
import { Suspense } from "react";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { CashForm } from "@/components/admin/accounting/CashForm";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAccountingSettings, getLedgerAccounts } from "@/lib/account/session";
import { parseCashKind } from "@/lib/accounting/cash";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/cash/new">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.cashNew);
}

type Search = PageProps<"/[locale]/admin/accounting/cash/new">["searchParams"];

/** A new expense, receipt, payment or transfer (accounting.manage); ?kind= chooses the first kind shown. */
async function NewCash({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: Search }) {
  const user = await requirePermission(locale, "accounting.manage", `/${locale}/admin/accounting/cash/new`);
  const kind = parseCashKind((await searchParams).kind);
  const [accounts, settings] = await Promise.all([getLedgerAccounts(), getAccountingSettings()]);
  return (
    <AdminShell locale={locale} texts={texts} current="cash" permissions={user.permissions}>
      <Link href={`/${locale}/admin/accounting/cash`} className="text-sm text-primary hover:underline">
        {texts.backToCash}
      </Link>
      <AdminCard title={texts.cashNew} id="cash-new">
        <CashForm locale={locale} texts={texts} accounts={accounts ?? []} currency={settings?.currency ?? ""} kind={kind} />
      </AdminCard>
    </AdminShell>
  );
}

export default async function NewCashPage({ params, searchParams }: PageProps<"/[locale]/admin/accounting/cash/new">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <NewCash locale={locale} texts={dict.admin} searchParams={searchParams} />
    </Suspense>
  );
}
