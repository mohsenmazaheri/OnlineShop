// @vitest-environment jsdom
import { cleanup, render, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { AccountLedgerReport, BalanceSheetReport, InventoryValueReport, ProfitAndLossReport, SalesReport, TaxReport } from "@/lib/account/session";
import en from "@/lib/i18n/dictionaries/en.json";
import { BalanceSheetView, InventoryView, LedgerView, ProfitLossView, SalesView, TaxView } from "./ReportViews";

const texts = en.admin;
afterEach(cleanup);

const line = (accountId: string, code: string, name: string, depth: number, amount: number, isHeader = false) => ({ accountId, code, name, depth, isHeader, amount });

describe("ReportViews", () => {
  it("shows profit and loss with links to each account's ledger", () => {
    const report: ProfitAndLossReport = {
      from: "2026-12-01", to: "2026-12-15", currency: "EUR",
      income: [line("g4", "4", "Income", 0, 125, true), line("a1", "4100", "Sales", 1, 150), line("a2", "4400", "Returns", 1, -25)], totalIncome: 125,
      expenses: [line("a3", "5100", "Cost", 0, 60)], totalExpenses: 60, costOfGoodsSold: 60, grossProfit: 65, netProfit: 65,
    };
    render(<ProfitLossView locale="en" texts={texts} report={report} />);
    expect(screen.getByRole("link", { name: "Sales" }).getAttribute("href")).toBe("/en/admin/accounting/reports/ledger?accountId=a1&from=2026-12-01&to=2026-12-15");
    expect(screen.getByText("-€25")).toBeTruthy();
    const net = screen.getByText(texts.reportNetProfit).closest("tr")!;
    expect(within(net).getByText("€65").className).toContain("text-success");
  });

  it("says whether the balance sheet balances", () => {
    const report: BalanceSheetReport = {
      asOf: "2026-12-15", currency: "EUR", assets: [line("b", "1110", "Bank", 0, 100)], totalAssets: 100, liabilities: [], totalLiabilities: 0,
      equity: [line("c", "3100", "Capital", 0, 90)], profit: 10, totalEquity: 100, balanced: true,
    };
    const { unmount } = render(<BalanceSheetView locale="en" texts={texts} report={report} />);
    expect(screen.getByText(texts.reportBalanced)).toBeTruthy();
    expect(within(screen.getByText(texts.reportProfit).closest("tr")!).getByText("€10")).toBeTruthy();
    unmount();
    render(<BalanceSheetView locale="en" texts={texts} report={{ ...report, balanced: false }} />);
    expect(screen.getByText(texts.reportUnbalanced)).toBeTruthy();
  });

  it("runs an account's ledger from its opening balance", () => {
    const report: AccountLedgerReport = {
      accountId: "b", code: "1110", name: "Bank", type: "Asset", from: "2026-12-01", to: "2026-12-15", currency: "EUR", opening: 1000,
      lines: [{ entryId: "e1", number: 7, date: "2026-12-10", description: "Rent", memo: "Landlord", debit: 0, credit: 15, balance: 985 }],
      totalDebit: 0, totalCredit: 15, closing: 985, truncated: true,
    };
    render(<LedgerView locale="en" texts={texts} report={report} />);
    expect(screen.getByText(texts.reportTruncated)).toBeTruthy();
    expect(screen.getByRole("link", { name: "#7" }).getAttribute("href")).toBe("/en/admin/accounting/journal/e1");
    expect(screen.getByText("Landlord")).toBeTruthy();
    expect(within(screen.getByText(texts.reportClosing).closest("tr")!).getAllByText("€985")).toHaveLength(1);
  });

  it("lists sales and tax by month", () => {
    const row = { start: "2026-12-01", end: "2026-12-31", invoices: 2, sales: 150, shipping: 10, discounts: 5, returns: 30, netSales: 125, costOfGoodsSold: 60, grossProfit: 65, tax: 21 };
    const sales: SalesReport = { from: "2026-12-01", to: "2026-12-15", currency: "EUR", groupBy: "Month", rows: [row], total: row };
    const { unmount } = render(<SalesView locale="en" texts={texts} report={sales} />);
    expect(screen.getByText("December 2026")).toBeTruthy();
    expect(screen.getAllByText("€125")).toHaveLength(2);
    unmount();

    const { unmount: unmountEmpty } = render(<SalesView locale="en" texts={texts} report={{ ...sales, rows: [] }} />);
    expect(screen.getByText(texts.reportEmpty)).toBeTruthy();
    unmountEmpty();

    const tax: TaxReport = {
      from: "2026-12-01", to: "2026-12-15", currency: "EUR", groupBy: "Month", opening: 4,
      rows: [{ start: "2026-12-01", end: "2026-12-31", collected: 21, paid: 11, balance: 14 }], collected: 21, paid: 11, closing: 14,
    };
    render(<TaxView locale="en" texts={texts} report={tax} />);
    expect(within(screen.getByText(texts.reportOpening).closest("tr")!).getByText("€4")).toBeTruthy();
    expect(screen.getAllByText("€14")).toHaveLength(2);
  });

  it("values the stock and warns about items without cost", () => {
    const report: InventoryValueReport = {
      currency: "EUR", quantity: 7, value: 50, withoutCost: 1, ledgerBalance: 140, difference: -90,
      rows: [
        { itemId: "i1", productNumber: 1001, name: "Phone", sku: "COST-1", quantity: 4, averageCost: 12.5, value: 50 },
        { itemId: "i2", productNumber: 1002, name: "Case", sku: "FREE-1", quantity: 3, averageCost: null, value: 0 },
      ],
    };
    render(<InventoryView locale="en" texts={texts} report={report} />);
    expect(screen.getByText(texts.reportNoCost.replace("{count}", "1"))).toBeTruthy();
    expect(screen.getByText("-€90").className).toContain("text-warning");
    expect(within(screen.getByText("FREE-1").closest("tr")!).getByText("—")).toBeTruthy();
  });
});
