import Link from "next/link";
import { Suspense } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { CashTable, MoneyBalances } from "@/components/admin/accounting/CashViews";
import { ButtonLink } from "@/components/ui/Button";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAccountingSettings, getCashTransactions, getLedgerAccounts } from "@/lib/account/session";
import { cashKinds } from "@/lib/accounting/cash";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";
import { formatNumber } from "@/lib/i18n/format-money";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/cash">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.cashTitle);
}

type Search = PageProps<"/[locale]/admin/accounting/cash">["searchParams"];

const isoDate = (value: unknown) => (typeof value === "string" && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : "");
const isId = (value: unknown): value is string => typeof value === "string" && /^[0-9a-f-]{36}$/i.test(value);

/** Cash and bank (accounting.view): money account balances, then the transactions; a GET form filters (no JavaScript needed). */
async function Cash({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: Search }) {
  const user = await requirePermission(locale, "accounting.view", `/${locale}/admin/accounting/cash`);
  const query = await searchParams;
  const from = isoDate(query.from);
  const to = isoDate(query.to);
  const kind = cashKinds.find((k) => k === query.kind) ?? "";
  const accountId = isId(query.accountId) ? query.accountId : "";
  const q = typeof query.q === "string" ? query.q.trim().slice(0, 100) : "";
  const page = Math.max(1, Number(query.page) || 1);
  const booked = Number(query.booked) || 0;
  const [list, accounts, settings] = await Promise.all([
    getCashTransactions({ from, to, kind, accountId, q, page }),
    getLedgerAccounts(),
    getAccountingSettings(),
  ]);
  const result = list ?? { items: [], total: 0, page: 1, pageSize: 30 };
  const pages = Math.max(1, Math.ceil(result.total / result.pageSize));
  const currency = settings?.currency ?? "";
  const money = (accounts ?? []).filter((a) => a.isMoney && a.isPostable);
  const href = (p: number) => {
    const search = new URLSearchParams();
    for (const [key, value] of Object.entries({ from, to, kind, accountId, q })) if (value) search.set(key, value);
    if (p > 1) search.set("page", String(p));
    const text = search.toString();
    return `/${locale}/admin/accounting/cash${text ? `?${text}` : ""}`;
  };
  const field = "h-11 rounded-xl border border-border bg-surface px-3";
  const canManage = user.permissions.includes("accounting.manage");

  return (
    <AdminShell locale={locale} texts={texts} current="cash" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.cashIntro}</p>
      {booked > 0 && <FormAlert kind="success">{texts.cashBooked.replace("{number}", formatNumber(booked, locale))}</FormAlert>}
      {canManage && (
        <div className="flex flex-wrap gap-2">
          {cashKinds.map((k, i) => (
            <ButtonLink key={k} href={`/${locale}/admin/accounting/cash/new?kind=${k}`} variant={i === 0 ? "primary" : "secondary"}>
              {texts.cashNewKinds[k]}
            </ButtonLink>
          ))}
        </div>
      )}
      <AdminCard title={texts.cashBalances} id="balances">
        <MoneyBalances locale={locale} texts={texts} accounts={money} currency={currency} />
      </AdminCard>
      <AdminCard title={texts.cashTitle} id="cash">
        <form method="get" className="mb-4 flex flex-wrap items-end gap-2">
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.journalFrom}</span>
            <input type="date" name="from" defaultValue={from} dir="ltr" className={field} />
          </label>
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.journalTo}</span>
            <input type="date" name="to" defaultValue={to} dir="ltr" className={field} />
          </label>
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.cashKind}</span>
            <select name="kind" defaultValue={kind} className={field}>
              <option value="">{texts.cashAllKinds}</option>
              {cashKinds.map((k) => (
                <option key={k} value={k}>
                  {texts.cashKinds[k]}
                </option>
              ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.entryAccount}</span>
            <select name="accountId" defaultValue={accountId} className={field}>
              <option value="">{texts.cashAllAccounts}</option>
              {(accounts ?? [])
                .filter((a) => a.isPostable)
                .map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.code} · {a.name}
                  </option>
                ))}
            </select>
          </label>
          <label className="flex min-w-48 flex-1 flex-col gap-1 text-sm">
            <span className="font-medium">{texts.cashSearch}</span>
            <input name="q" defaultValue={q} maxLength={100} className={field} />
          </label>
          <button type="submit" className="h-11 rounded-xl border border-border px-4 text-sm font-medium hover:bg-surface-muted">
            {texts.journalFilter}
          </button>
        </form>
        <CashTable locale={locale} texts={texts} page={result} currency={currency} />
        {pages > 1 && (
          <nav aria-label={texts.cashTitle} className="mt-4 flex justify-between text-sm">
            {result.page > 1 ? <Link href={href(result.page - 1)} className="text-primary hover:underline">‹ {result.page - 1}</Link> : <span />}
            {result.page < pages ? <Link href={href(result.page + 1)} className="text-primary hover:underline">{result.page + 1} ›</Link> : <span />}
          </nav>
        )}
      </AdminCard>
    </AdminShell>
  );
}

export default async function CashPage({ params, searchParams }: PageProps<"/[locale]/admin/accounting/cash">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Cash locale={locale} texts={dict.admin} searchParams={searchParams} />
    </Suspense>
  );
}
