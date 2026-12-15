import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { AdminCard, AdminShell } from "@/components/admin/AdminShell";
import { EntryDetails } from "@/components/admin/accounting/AccountingViews";
import { EntryEditor, ReverseEntryForm } from "@/components/admin/accounting/EntryEditor";
import { requirePermission } from "@/lib/admin/access";
import { accountMetadata, routeLocale } from "@/lib/account/page-helpers";
import { getAccountingSettings, getJournalEntry, getLedgerAccounts } from "@/lib/account/session";
import { getDictionary } from "@/lib/i18n/dictionaries";
import { formatNumber } from "@/lib/i18n/format-money";

export async function generateMetadata({ params }: PageProps<"/[locale]/admin/accounting/journal/[id]">) {
  const dict = await getDictionary(routeLocale((await params).locale));
  return accountMetadata(dict.admin.journalTitle);
}

type Params = PageProps<"/[locale]/admin/accounting/journal/[id]">["params"];

/** One entry (accounting.view): a draft opens in the editor (accounting.manage), a posted one shows with "reverse". */
async function Entry({ params }: { params: Params }) {
  const { locale: raw, id } = await params;
  const locale = routeLocale(raw);
  const texts = (await getDictionary(locale)).admin;
  const user = await requirePermission(locale, "accounting.view", `/${locale}/admin/accounting/journal/${id}`);
  if (!/^[0-9a-f-]{36}$/i.test(id)) notFound();
  const [entry, settings, accounts] = await Promise.all([getJournalEntry(id), getAccountingSettings(), getLedgerAccounts()]);
  if (!entry) notFound();
  const canManage = user.permissions.includes("accounting.manage");
  const currency = settings?.currency ?? "";
  const title = entry.number === null ? texts.entryStatus.Draft : `${texts.entryNumber} ${formatNumber(entry.number, locale)}`;

  return (
    <AdminShell locale={locale} texts={texts} current="journal" permissions={user.permissions}>
      <Link href={`/${locale}/admin/accounting/journal`} className="text-sm text-primary hover:underline">
        {texts.backToJournal}
      </Link>
      <AdminCard title={`${title} · ${entry.description}`} id="entry">
        {entry.canEdit && canManage ? (
          <EntryEditor
            locale={locale}
            texts={texts}
            accounts={(accounts ?? []).filter((a) => a.isPostable && a.isActive)}
            currency={currency}
            entry={entry}
          />
        ) : (
          <div className="flex flex-col gap-4">
            <EntryDetails locale={locale} texts={texts} entry={entry} currency={currency} />
            {entry.canReverse && canManage && <ReverseEntryForm texts={texts} entryId={entry.id} />}
          </div>
        )}
      </AdminCard>
    </AdminShell>
  );
}

/** The entry's id (and locale) are read inside Suspense: the page is rendered per request. */
export default function EntryPage({ params }: PageProps<"/[locale]/admin/accounting/journal/[id]">) {
  return (
    <Suspense fallback={<p role="status" className="p-6">…</p>}>
      <Entry params={params} />
    </Suspense>
  );
}
