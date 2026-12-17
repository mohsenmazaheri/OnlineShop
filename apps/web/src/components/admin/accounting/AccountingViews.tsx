import Link from "next/link";
import { Badge } from "@/components/ui/Surface";
import type { JournalEntryView, JournalPage, TrialBalanceView } from "@/lib/account/session";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatMoney, formatNumber } from "@/lib/i18n/format-money";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["admin"];

/** A date of the books (yyyy-mm-dd) in the page's calendar. */
function day(date: string, locale: string): string {
  return formatDate(`${date}T12:00:00Z`, locale);
}

/** The journal: number, date, description, amount and what kind of entry each is; drafts first. Presentation only. */
export function JournalTable({ locale, texts, page, currency }: { locale: string; texts: Texts; page: JournalPage; currency: string }) {
  if (page.items.length === 0) return <p className="text-sm text-muted">{texts.journalEmpty}</p>;
  return (
    <TableScroll label={texts.navJournal}>
      <table className="w-full text-sm">
        <thead className="text-xs text-muted">
          <tr>
            <th className="p-2 text-start font-medium">{texts.entryNumber}</th>
            <th className="p-2 text-start font-medium">{texts.entryDate}</th>
            <th className="p-2 text-start font-medium">{texts.entryDescription}</th>
            <th className="p-2 text-end font-medium">{texts.entryTotal}</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border">
          {page.items.map((e) => (
            <tr key={e.id}>
              <td className="p-2" dir="ltr">
                {e.number === null ? "—" : `#${formatNumber(e.number, locale)}`}
              </td>
              <td className="p-2 whitespace-nowrap">{day(e.date, locale)}</td>
              <td className="p-2">
                <Link href={`/${locale}/admin/accounting/journal/${e.id}`} className="font-medium text-primary hover:underline">
                  {e.description}
                </Link>{" "}
                <span className="inline-flex flex-wrap gap-1 align-middle">
                  {e.status === "Draft" && <Badge tone="warning">{texts.entryStatus.Draft}</Badge>}
                  {e.automatic && <Badge>{texts.entryAutomatic}</Badge>}
                  {e.reversed && <Badge tone="danger">{texts.entryReversed}</Badge>}
                  {e.isReversal && <Badge>{texts.entryReversal}</Badge>}
                </span>
              </td>
              <td className="p-2 text-end" dir="ltr">
                {formatMoney(e.total, currency, locale)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </TableScroll>
  );
}

/** A posted entry: its number, date, lines and links to the entry it reverses or that reversed it. */
export function EntryDetails({ locale, texts, entry, currency }: { locale: string; texts: Texts; entry: JournalEntryView; currency: string }) {
  const money = (amount: number) => (amount === 0 ? "" : formatMoney(amount, currency, locale));
  const link = (id: string | null, number: number | null, text: string) =>
    id && number !== null ? (
      <Link href={`/${locale}/admin/accounting/journal/${id}`} className="text-primary hover:underline">
        {text.replace("{number}", formatNumber(number, locale))}
      </Link>
    ) : null;
  return (
    <div className="flex flex-col gap-3">
      <p className="flex flex-wrap items-center gap-2 text-sm">
        <span>{day(entry.date, locale)}</span>
        <Badge tone={entry.status === "Posted" ? "success" : "warning"}>{texts.entryStatus[entry.status]}</Badge>
        {entry.automatic && <Badge>{texts.entryAutomatic}</Badge>}
        {entry.postedUtc && <span className="text-muted">{texts.entryPostedOn.replace("{date}", formatDate(entry.postedUtc, locale, true))}</span>}
      </p>
      {entry.sourceKey && (
        <p className="text-xs text-muted">
          {texts.entrySource}: <span dir="ltr">{entry.sourceKey}</span>
        </p>
      )}
      {link(entry.reversesId, entry.reversesNumber, texts.entryReverses)}
      {link(entry.reversedById, entry.reversedByNumber, texts.entryReversedBy)}
      <TableScroll label={texts.entryLines}>
        <table className="w-full text-sm">
          <caption className="sr-only">{texts.entryLines}</caption>
          <thead className="text-xs text-muted">
            <tr>
              <th className="p-2 text-start font-medium">{texts.entryAccount}</th>
              <th className="p-2 text-start font-medium">{texts.entryMemo}</th>
              <th className="p-2 text-end font-medium">{texts.entryDebit}</th>
              <th className="p-2 text-end font-medium">{texts.entryCredit}</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-border">
            {entry.lines.map((l, index) => (
              <tr key={index}>
                <td className="p-2">
                  <span dir="ltr">{l.accountCode}</span> · {l.accountName}
                </td>
                <td className="p-2 text-muted">
                  {l.memo}
                  {l.currency && l.currencyAmount !== null && (
                    <span className="block text-xs" dir="ltr">
                      {formatMoney(l.currencyAmount, l.currency, locale)}
                    </span>
                  )}
                </td>
                <td className="p-2 text-end" dir="ltr">
                  {money(l.debit)}
                </td>
                <td className="p-2 text-end" dir="ltr">
                  {money(l.credit)}
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr className="font-bold">
              <td className="p-2" colSpan={2}>
                {texts.entryTotals}
              </td>
              <td className="p-2 text-end" dir="ltr">
                {formatMoney(entry.total, currency, locale)}
              </td>
              <td className="p-2 text-end" dir="ltr">
                {formatMoney(entry.total, currency, locale)}
              </td>
            </tr>
          </tfoot>
        </table>
      </TableScroll>
    </div>
  );
}

/** The trial balance: each account's debits, credits and balance on its side, with the totals. */
export function TrialBalanceTable({ locale, texts, trial }: { locale: string; texts: Texts; trial: TrialBalanceView }) {
  if (trial.rows.length === 0) return <p className="text-sm text-muted">{texts.trialEmpty}</p>;
  const money = (amount: number) => (amount === 0 ? "" : formatMoney(amount, trial.currency, locale));
  return (
    <TableScroll label={texts.navTrialBalance}>
      <table className="w-full text-sm">
        <thead className="text-xs text-muted">
          <tr>
            <th className="p-2 text-start font-medium">{texts.entryAccount}</th>
            <th className="p-2 text-end font-medium">{texts.entryDebit}</th>
            <th className="p-2 text-end font-medium">{texts.entryCredit}</th>
            <th className="p-2 text-end font-medium">{texts.trialDebitBalance}</th>
            <th className="p-2 text-end font-medium">{texts.trialCreditBalance}</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border">
          {trial.rows.map((r) => (
            <tr key={r.accountId}>
              <td className="p-2">
                <span dir="ltr">{r.code}</span> · {r.name}
              </td>
              <td className="p-2 text-end" dir="ltr">
                {money(r.debit)}
              </td>
              <td className="p-2 text-end" dir="ltr">
                {money(r.credit)}
              </td>
              <td className="p-2 text-end" dir="ltr">
                {money(r.debitBalance)}
              </td>
              <td className="p-2 text-end" dir="ltr">
                {money(r.creditBalance)}
              </td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr className="font-bold">
            <td className="p-2" colSpan={3}>
              {texts.trialTotal}
            </td>
            <td className="p-2 text-end" dir="ltr">
              {formatMoney(trial.totalDebit, trial.currency, locale)}
            </td>
            <td className="p-2 text-end" dir="ltr">
              {formatMoney(trial.totalCredit, trial.currency, locale)}
            </td>
          </tr>
        </tfoot>
      </table>
    </TableScroll>
  );
}
