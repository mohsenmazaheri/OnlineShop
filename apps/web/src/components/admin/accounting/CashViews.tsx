import Link from "next/link";
import { Badge } from "@/components/ui/Surface";
import type { CashPage, LedgerAccount } from "@/lib/account/session";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatMoney, formatNumber } from "@/lib/i18n/format-money";
import { TableScroll } from "@/components/ui/TableScroll";

type Texts = Dictionary["admin"];

/** The money accounts (cash, bank, gateways) with their balances; each links to its transactions. Presentation only. */
export function MoneyBalances({ locale, texts, accounts, currency }: { locale: string; texts: Texts; accounts: LedgerAccount[]; currency: string }) {
  if (accounts.length === 0) return <p className="text-sm text-muted">{texts.cashNoMoneyAccounts}</p>;
  return (
    <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
      {accounts.map((a) => (
        <li key={a.id}>
          <Link
            href={`/${locale}/admin/accounting/cash?accountId=${a.id}`}
            className="flex flex-col gap-1 rounded-xl border border-border p-3 hover:border-primary"
          >
            <span className="text-sm text-muted">
              <span dir="ltr">{a.code}</span> · {a.name}
            </span>
            <span className={`text-lg font-bold ${a.balance < 0 ? "text-danger" : ""}`} dir="ltr">
              {formatMoney(a.balance, currency, locale)}
            </span>
            {!a.isActive && <Badge tone="warning">{texts.accountInactive}</Badge>}
          </Link>
        </li>
      ))}
    </ul>
  );
}

/**
 * Cash and bank transactions: entry number (links to the entry, where it can be reversed), date, kind, accounts,
 * party and reference, amount (a transfer's fee under it); voided ones are marked. Presentation only.
 */
export function CashTable({ locale, texts, page, currency }: { locale: string; texts: Texts; page: CashPage; currency: string }) {
  if (page.items.length === 0) return <p className="text-sm text-muted">{texts.cashEmpty}</p>;
  const money = (amount: number) => formatMoney(amount, currency, locale);
  return (
    <TableScroll label={texts.navCash}>
      <table className="w-full min-w-[44rem] text-sm">
        <thead className="text-xs text-muted">
          <tr>
            <th className="p-2 text-start font-medium">{texts.entryNumber}</th>
            <th className="p-2 text-start font-medium">{texts.entryDate}</th>
            <th className="p-2 text-start font-medium">{texts.cashKind}</th>
            <th className="p-2 text-start font-medium">{texts.entryDescription}</th>
            <th className="p-2 text-start font-medium">{texts.cashAccounts}</th>
            <th className="p-2 text-end font-medium">{texts.entryTotal}</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border">
          {page.items.map((t) => {
            const incoming = t.kind === "Receipt";
            return (
              <tr key={t.id} className={t.voided ? "text-muted" : ""}>
                <td className="p-2" dir="ltr">
                  <Link href={`/${locale}/admin/accounting/journal/${t.entryId}`} className="text-primary hover:underline">
                    {t.number === null ? "—" : `#${formatNumber(t.number, locale)}`}
                  </Link>
                </td>
                <td className="p-2 whitespace-nowrap">{formatDate(`${t.date}T12:00:00Z`, locale)}</td>
                <td className="p-2 whitespace-nowrap">
                  {texts.cashKinds[t.kind]} {t.voided && <Badge tone="danger">{texts.cashVoided}</Badge>}
                </td>
                <td className="p-2">
                  <span className={t.voided ? "line-through" : "font-medium"}>{t.description}</span>
                  {(t.party || t.reference) && (
                    <span className="block text-xs text-muted">{[t.party, t.reference].filter(Boolean).join(" · ")}</span>
                  )}
                </td>
                <td className="p-2 text-xs">
                  {incoming ? `${t.counterAccountName} → ${t.moneyAccountName}` : `${t.moneyAccountName} → ${t.counterAccountName}`}
                </td>
                <td className="p-2 text-end whitespace-nowrap" dir="ltr">
                  <span className={incoming ? "text-success" : ""}>{money(t.amount)}</span>
                  {t.fee > 0 && <span className="block text-xs text-muted">{texts.cashFeeShort.replace("{amount}", money(t.fee))}</span>}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </TableScroll>
  );
}
