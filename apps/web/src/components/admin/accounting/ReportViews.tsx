import Link from "next/link";
import type { ReactNode } from "react";
import { Badge } from "@/components/ui/Surface";
import type {
  AccountLedgerReport,
  BalanceSheetReport,
  InventoryValueReport,
  ProfitAndLossReport,
  SalesReport,
  StatementLine,
  TaxReport,
} from "@/lib/account/session";
import { periodLabel } from "@/lib/accounting/reports";
import type { Dictionary } from "@/lib/i18n/dictionaries";
import { formatDate } from "@/lib/i18n/format-date";
import { formatMoney, formatNumber } from "@/lib/i18n/format-money";

type Texts = Dictionary["admin"];

type Common = { locale: string; texts: Texts };

const day = (date: string, locale: string) => formatDate(`${date}T12:00:00Z`, locale);

function moneyIn(currency: string, locale: string) {
  return (amount: number) => formatMoney(amount, currency, locale);
}

const cell = "p-2";
const num = "p-2 text-end whitespace-nowrap tabular-nums";

/** A line in bold across the table (a section's title or total). */
function Strong({ label, amount, colSpan = 2 }: { label: string; amount?: string; colSpan?: number }) {
  return (
    <tr className="border-t border-border font-bold">
      <td className={cell} colSpan={colSpan}>
        {label}
      </td>
      <td className={num} dir="ltr">
        {amount ?? ""}
      </td>
    </tr>
  );
}

/** Accounts of one kind as an indented tree; each account links to its ledger for the same period. */
function StatementRows({ locale, lines, money, ledgerSearch }: { locale: string; lines: StatementLine[]; money: (n: number) => string; ledgerSearch: string }) {
  return lines.map((l) => (
    <tr key={l.accountId} className={l.isHeader ? "font-semibold" : ""}>
      <td className={`${cell} text-muted`} dir="ltr">
        {l.code}
      </td>
      <td className={cell} style={{ paddingInlineStart: `${0.5 + l.depth * 1.25}rem` }}>
        <Link href={`/${locale}/admin/accounting/reports/ledger?accountId=${l.accountId}${ledgerSearch ? `&${ledgerSearch}` : ""}`} className="hover:underline">
          {l.name}
        </Link>
      </td>
      <td className={num} dir="ltr">
        {money(l.amount)}
      </td>
    </tr>
  ));
}

function Table({ caption, head, children }: { caption: string; head: ReactNode; children: ReactNode }) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">{caption}</caption>
        <thead className="text-xs text-muted">{head}</thead>
        <tbody>{children}</tbody>
      </table>
    </div>
  );
}

function StatementHead({ texts }: { texts: Texts }) {
  return (
    <tr>
      <th className="w-24 p-2 text-start font-medium">{texts.accountCode}</th>
      <th className="p-2 text-start font-medium">{texts.entryAccount}</th>
      <th className="p-2 text-end font-medium">{texts.entryTotal}</th>
    </tr>
  );
}

/** Income and expenses of the period, the gross profit after the cost of goods sold, and the net profit. */
export function ProfitLossView({ locale, texts, report }: Common & { report: ProfitAndLossReport }) {
  const money = moneyIn(report.currency, locale);
  const ledger = `from=${report.from}&to=${report.to}`;
  return (
    <Table caption={texts.reportNames["profit-loss"]} head={<StatementHead texts={texts} />}>
      <Strong label={texts.reportIncome} />
      <StatementRows locale={locale} lines={report.income} money={money} ledgerSearch={ledger} />
      <Strong label={texts.reportTotalIncome} amount={money(report.totalIncome)} />
      <Strong label={texts.reportCogs} amount={money(report.costOfGoodsSold)} />
      <Strong label={texts.reportGrossProfit} amount={money(report.grossProfit)} />
      <Strong label={texts.reportExpenses} />
      <StatementRows locale={locale} lines={report.expenses} money={money} ledgerSearch={ledger} />
      <Strong label={texts.reportTotalExpenses} amount={money(report.totalExpenses)} />
      <tr className="border-t-2 border-foreground text-base font-bold">
        <td className={cell} colSpan={2}>
          {texts.reportNetProfit}
        </td>
        <td className={`${num} ${report.netProfit < 0 ? "text-danger" : "text-success"}`} dir="ltr">
          {money(report.netProfit)}
        </td>
      </tr>
    </Table>
  );
}

/** Assets against liabilities and equity (with the profit not yet closed) on a day; says whether both sides agree. */
export function BalanceSheetView({ locale, texts, report }: Common & { report: BalanceSheetReport }) {
  const money = moneyIn(report.currency, locale);
  const ledger = `to=${report.asOf}`;
  return (
    <div className="flex flex-col gap-3">
      <p>{report.balanced ? <Badge tone="success">{texts.reportBalanced}</Badge> : <Badge tone="danger">{texts.reportUnbalanced}</Badge>}</p>
      <Table caption={texts.reportNames["balance-sheet"]} head={<StatementHead texts={texts} />}>
        <Strong label={texts.reportAssets} />
        <StatementRows locale={locale} lines={report.assets} money={money} ledgerSearch={ledger} />
        <Strong label={texts.reportTotalAssets} amount={money(report.totalAssets)} />
        <Strong label={texts.reportLiabilities} />
        <StatementRows locale={locale} lines={report.liabilities} money={money} ledgerSearch={ledger} />
        <Strong label={texts.reportTotalLiabilities} amount={money(report.totalLiabilities)} />
        <Strong label={texts.reportEquity} />
        <StatementRows locale={locale} lines={report.equity} money={money} ledgerSearch={ledger} />
        <tr>
          <td className={cell} />
          <td className={cell}>{texts.reportProfit}</td>
          <td className={num} dir="ltr">
            {money(report.profit)}
          </td>
        </tr>
        <Strong label={texts.reportTotalEquity} amount={money(report.totalEquity)} />
        <Strong label={texts.reportLiabilitiesAndEquity} amount={money(report.totalLiabilities + report.totalEquity)} />
      </Table>
    </div>
  );
}

/** An account's lines with the balance before, after each line and at the end; each line links to its entry. */
export function LedgerView({ locale, texts, report }: Common & { report: AccountLedgerReport }) {
  const money = moneyIn(report.currency, locale);
  const amount = (n: number) => (n === 0 ? "" : money(n));
  return (
    <div className="flex flex-col gap-3">
      <p className="font-semibold">
        <span dir="ltr">{report.code}</span> · {report.name}
      </p>
      {report.truncated && <p className="text-sm text-warning">{texts.reportTruncated}</p>}
      <Table
        caption={texts.reportNames.ledger}
        head={
          <tr>
            <th className="p-2 text-start font-medium">{texts.entryDate}</th>
            <th className="p-2 text-start font-medium">{texts.entryNumber}</th>
            <th className="p-2 text-start font-medium">{texts.entryDescription}</th>
            <th className="p-2 text-end font-medium">{texts.entryDebit}</th>
            <th className="p-2 text-end font-medium">{texts.entryCredit}</th>
            <th className="p-2 text-end font-medium">{texts.accountBalance}</th>
          </tr>
        }
      >
        <tr className="font-semibold">
          <td className={cell}>{day(report.from, locale)}</td>
          <td className={cell} colSpan={4}>
            {texts.reportOpening}
          </td>
          <td className={num} dir="ltr">
            {money(report.opening)}
          </td>
        </tr>
        {report.lines.map((l, i) => (
          <tr key={`${l.entryId}-${i}`} className="border-t border-border">
            <td className={`${cell} whitespace-nowrap`}>{day(l.date, locale)}</td>
            <td className={cell} dir="ltr">
              <Link href={`/${locale}/admin/accounting/journal/${l.entryId}`} className="text-primary hover:underline">
                {l.number === null ? "—" : `#${formatNumber(l.number, locale)}`}
              </Link>
            </td>
            <td className={cell}>
              {l.description}
              {l.memo && <span className="block text-xs text-muted">{l.memo}</span>}
            </td>
            <td className={num} dir="ltr">
              {amount(l.debit)}
            </td>
            <td className={num} dir="ltr">
              {amount(l.credit)}
            </td>
            <td className={num} dir="ltr">
              {money(l.balance)}
            </td>
          </tr>
        ))}
        <tr className="border-t-2 border-foreground font-bold">
          <td className={cell}>{day(report.to, locale)}</td>
          <td className={cell} colSpan={2}>
            {texts.reportClosing}
          </td>
          <td className={num} dir="ltr">
            {money(report.totalDebit)}
          </td>
          <td className={num} dir="ltr">
            {money(report.totalCredit)}
          </td>
          <td className={num} dir="ltr">
            {money(report.closing)}
          </td>
        </tr>
      </Table>
    </div>
  );
}

/** Sales by day or month: invoices, sales, shipping, discounts, returns, net sales, cost, gross profit and tax. */
export function SalesView({ locale, texts, report }: Common & { report: SalesReport }) {
  const money = moneyIn(report.currency, locale);
  if (report.rows.length === 0) return <p className="text-sm text-muted">{texts.reportEmpty}</p>;
  const columns = [
    texts.reportPeriod, texts.reportInvoices, texts.reportSales, texts.reportShipping, texts.reportDiscounts, texts.reportReturns,
    texts.reportNetSales, texts.reportCogs, texts.reportGrossProfit, texts.reportTax,
  ];
  const cells = (r: SalesReport["total"]) => [
    formatNumber(r.invoices, locale), money(r.sales), money(r.shipping), money(r.discounts), money(r.returns), money(r.netSales),
    money(r.costOfGoodsSold), money(r.grossProfit), money(r.tax),
  ];
  return (
    <Table
      caption={texts.reportNames.sales}
      head={
        <tr>
          {columns.map((c, i) => (
            <th key={c} className={`p-2 font-medium ${i === 0 ? "text-start" : "text-end"}`}>
              {c}
            </th>
          ))}
        </tr>
      }
    >
      {report.rows.map((r) => (
        <tr key={r.start} className="border-t border-border">
          <td className={`${cell} whitespace-nowrap`}>{periodLabel(r.start, report.groupBy, locale)}</td>
          {cells(r).map((v, i) => (
            <td key={i} className={num} dir="ltr">
              {v}
            </td>
          ))}
        </tr>
      ))}
      <tr className="border-t-2 border-foreground font-bold">
        <td className={cell}>{texts.entryTotals}</td>
        {cells(report.total).map((v, i) => (
          <td key={i} className={num} dir="ltr">
            {v}
          </td>
        ))}
      </tr>
    </Table>
  );
}

/** The tax account by day or month: owed at the start, collected, paid, owed after each row and at the end. */
export function TaxView({ locale, texts, report }: Common & { report: TaxReport }) {
  const money = moneyIn(report.currency, locale);
  return (
    <Table
      caption={texts.reportNames.tax}
      head={
        <tr>
          <th className="p-2 text-start font-medium">{texts.reportPeriod}</th>
          <th className="p-2 text-end font-medium">{texts.reportCollected}</th>
          <th className="p-2 text-end font-medium">{texts.reportPaid}</th>
          <th className="p-2 text-end font-medium">{texts.reportOwed}</th>
        </tr>
      }
    >
      <tr className="font-semibold">
        <td className={cell} colSpan={3}>
          {texts.reportOpening}
        </td>
        <td className={num} dir="ltr">
          {money(report.opening)}
        </td>
      </tr>
      {report.rows.map((r) => (
        <tr key={r.start} className="border-t border-border">
          <td className={`${cell} whitespace-nowrap`}>{periodLabel(r.start, report.groupBy, locale)}</td>
          <td className={num} dir="ltr">
            {money(r.collected)}
          </td>
          <td className={num} dir="ltr">
            {money(r.paid)}
          </td>
          <td className={num} dir="ltr">
            {money(r.balance)}
          </td>
        </tr>
      ))}
      <tr className="border-t-2 border-foreground font-bold">
        <td className={cell}>{texts.entryTotals}</td>
        <td className={num} dir="ltr">
          {money(report.collected)}
        </td>
        <td className={num} dir="ltr">
          {money(report.paid)}
        </td>
        <td className={num} dir="ltr">
          {money(report.closing)}
        </td>
      </tr>
    </Table>
  );
}

/** Every item in stock at its average cost, the total, and how it compares with the inventory account. */
export function InventoryView({ locale, texts, report }: Common & { report: InventoryValueReport }) {
  const money = moneyIn(report.currency, locale);
  return (
    <div className="flex flex-col gap-3">
      <dl className="grid gap-3 sm:grid-cols-3">
        {[
          [texts.reportValue, money(report.value)],
          [texts.reportLedgerBalance, money(report.ledgerBalance)],
          [texts.reportDifference, money(report.difference)],
        ].map(([label, value], i) => (
          <div key={label} className="rounded-xl border border-border p-3">
            <dt className="text-sm text-muted">{label}</dt>
            <dd className={`text-lg font-bold ${i === 2 && report.difference !== 0 ? "text-warning" : ""}`} dir="ltr">
              {value}
            </dd>
          </div>
        ))}
      </dl>
      {report.withoutCost > 0 && <p className="text-sm text-warning">{texts.reportNoCost.replace("{count}", formatNumber(report.withoutCost, locale))}</p>}
      {report.rows.length === 0 ? (
        <p className="text-sm text-muted">{texts.reportEmpty}</p>
      ) : (
        <Table
          caption={texts.reportNames.inventory}
          head={
            <tr>
              <th className="p-2 text-start font-medium">{texts.reportProduct}</th>
              <th className="p-2 text-start font-medium">{texts.reportSku}</th>
              <th className="p-2 text-end font-medium">{texts.reportQuantity}</th>
              <th className="p-2 text-end font-medium">{texts.reportAverageCost}</th>
              <th className="p-2 text-end font-medium">{texts.reportValue}</th>
            </tr>
          }
        >
          {report.rows.map((r) => (
            <tr key={r.itemId} className="border-t border-border">
              <td className={cell}>
                <span className="text-muted" dir="ltr">
                  {r.productNumber}
                </span>{" "}
                {r.name}
              </td>
              <td className={cell} dir="ltr">
                {r.sku}
              </td>
              <td className={num} dir="ltr">
                {formatNumber(r.quantity, locale)}
              </td>
              <td className={num} dir="ltr">
                {r.averageCost === null ? "—" : money(r.averageCost)}
              </td>
              <td className={num} dir="ltr">
                {money(r.value)}
              </td>
            </tr>
          ))}
          <tr className="border-t-2 border-foreground font-bold">
            <td className={cell} colSpan={2}>
              {texts.entryTotals}
            </td>
            <td className={num} dir="ltr">
              {formatNumber(report.quantity, locale)}
            </td>
            <td className={num} />
            <td className={num} dir="ltr">
              {money(report.value)}
            </td>
          </tr>
        </Table>
      )}
    </div>
  );
}
