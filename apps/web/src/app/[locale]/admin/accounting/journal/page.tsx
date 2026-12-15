import Link from "next/link";
import { Suspense } from "react";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { JournalTable } from "@/components/admin/accounting/AccountingViews";
import { ButtonLink } from "@/components/ui/Button";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAccountingSettings, getJournal } from "@/lib/account/session";
import type { Locale } from "@/lib/i18n/config";
import { getDictionary, type Dictionary } from "@/lib/i18n/dictionaries";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/journal">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.journalTitle);
}

type Search = PageProps<"/[locale]/admin/accounting/journal">["searchParams"];

const isoDate = (value: unknown) => (typeof value === "string" && /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : "");

/** The journal (accounting.view): drafts first, then the newest posted entries; a GET form filters (no JavaScript needed). */
async function Journal({ locale, texts, searchParams }: { locale: Locale; texts: Dictionary["admin"]; searchParams: Search }) {
  const user = await requirePermission(locale, "accounting.view", `/${locale}/admin/accounting/journal`);
  const query = await searchParams;
  const from = isoDate(query.from);
  const to = isoDate(query.to);
  const q = typeof query.q === "string" ? query.q.trim().slice(0, 100) : "";
  const page = Math.max(1, Number(query.page) || 1);
  const [journal, settings] = await Promise.all([getJournal({ from, to, q, page }), getAccountingSettings()]);
  const result = journal ?? { items: [], total: 0, page: 1, pageSize: 30 };
  const pages = Math.max(1, Math.ceil(result.total / result.pageSize));
  const href = (p: number) => {
    const search = new URLSearchParams();
    if (from) search.set("from", from);
    if (to) search.set("to", to);
    if (q) search.set("q", q);
    if (p > 1) search.set("page", String(p));
    const text = search.toString();
    return `/${locale}/admin/accounting/journal${text ? `?${text}` : ""}`;
  };
  const field = "h-11 rounded-xl border border-border bg-surface px-3";

  return (
    <AdminShell locale={locale} texts={texts} current="journal" permissions={user.permissions}>
      <p className="text-sm text-muted">{texts.journalIntro}</p>
      {user.permissions.includes("accounting.manage") && (
        <div>
          <ButtonLink href={`/${locale}/admin/accounting/journal/new`}>{texts.entryNew}</ButtonLink>
        </div>
      )}
      <AdminCard title={texts.journalTitle} id="journal">
        <form method="get" className="mb-4 flex flex-wrap items-end gap-2">
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.journalFrom}</span>
            <input type="date" name="from" defaultValue={from} dir="ltr" className={field} />
          </label>
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{texts.journalTo}</span>
            <input type="date" name="to" defaultValue={to} dir="ltr" className={field} />
          </label>
          <label className="flex min-w-48 flex-1 flex-col gap-1 text-sm">
            <span className="font-medium">{texts.journalSearch}</span>
            <input name="q" defaultValue={q} maxLength={100} className={field} />
          </label>
          <button type="submit" className="h-11 rounded-xl border border-border px-4 text-sm font-medium hover:bg-surface-muted">
            {texts.journalFilter}
          </button>
        </form>
        <JournalTable locale={locale} texts={texts} page={result} currency={settings?.currency ?? ""} />
        {pages > 1 && (
          <nav aria-label={texts.journalTitle} className="mt-4 flex justify-between text-sm">
            {result.page > 1 ? <Link href={href(result.page - 1)} className="text-primary hover:underline">‹ {result.page - 1}</Link> : <span />}
            {result.page < pages ? <Link href={href(result.page + 1)} className="text-primary hover:underline">{result.page + 1} ›</Link> : <span />}
          </nav>
        )}
      </AdminCard>
    </AdminShell>
  );
}

export default async function JournalPage({ params, searchParams }: PageProps<"/[locale]/admin/accounting/journal">) {
  const locale = routeLocale((await params).locale);
  const dict = await getDictionary(locale);
  return (
    <Suspense fallback={<p role="status" className="p-6">{dict.account.working}</p>}>
      <Journal locale={locale} texts={dict.admin} searchParams={searchParams} />
    </Suspense>
  );
}
