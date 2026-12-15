import { Suspense } from "react";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { TrialBalanceTable } from "@/components/admin/accounting/AccountingViews";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getTrialBalance } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/trial-balance">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.trialTitle);
}

type Search = PageProps<"/[locale]/admin/accounting/trial-balance">["searchParams"];

/** The trial balance on a date (accounting.view), chosen with a GET form. */
async function Trial({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: Search }) {
  const user = await requirePermission(locale, "accounting.view", `/${locale}/admin/accounting/trial-balance`);
  const query = await searchParams;
  const asOf = typeof query.asOf === "string" && /^\d{4}-\d{2}-\d{2}$/.test(query.asOf) ? query.asOf : undefined;
  const trial = await getTrialBalance(asOf);

  return (
    <AdminShell locale={locale} texts={texts} current="trialBalance" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.trialIntro}</p>
      <AdminCard title={texts.trialTitle} id="trial">
        <form method="get" className="mb-4 flex flex-wrap items-end gap-2">
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.trialAsOf}</span>
            <input type="date" name="asOf" defaultValue={trial?.asOf ?? asOf ?? ""} dir="ltr" className="h-11 rounded-xl border border-border bg-surface px-3" />
          </label>
          <button type="submit" className="h-11 rounded-xl border border-border px-4 text-sm font-medium hover:bg-surface-muted">
            {texts.journalFilter}
          </button>
        </form>
        {trial ? <TrialBalanceTable locale={locale} texts={texts} trial={trial} /> : <p className="text-sm text-muted">{texts.trialEmpty}</p>}
      </AdminCard>
    </AdminShell>
  );
}

export default async function TrialBalancePage({ params, searchParams }: PageProps<"/[locale]/admin/accounting/trial-balance">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Trial locale={locale} texts={dict.admin} searchParams={searchParams} />
    </Suspense>
  );
}
