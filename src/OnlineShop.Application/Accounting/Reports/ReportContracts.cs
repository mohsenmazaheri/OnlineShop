using OnlineShop.Domain.Accounting;

namespace OnlineShop.Application.Accounting;

/// <summary>Rows of a report by day or by month (a month of the reader's calendar: Persian for fa).</summary>
public enum ReportGrouping
{
    Month,
    Day,
}

/// <summary>What a report is asked for; each report reads the parts it needs (dates default to this month up to today).</summary>
public sealed record ReportQuery(DateOnly? From = null, DateOnly? To = null, DateOnly? AsOf = null, Guid? AccountId = null, ReportGrouping? GroupBy = null);

/// <summary>An account in a statement; a header adds up its accounts. <see cref="Amount"/> is on the statement's side.</summary>
public sealed record StatementLine(Guid AccountId, string Code, string Name, int Depth, bool IsHeader, decimal Amount);

/// <summary>
/// Profit and loss for a period: income (net of discounts and returns) and expenses, the gross profit (income less the
/// cost of goods sold) and the net profit.
/// </summary>
public sealed record ProfitAndLoss(
    DateOnly From, DateOnly To, string Currency, IReadOnlyList<StatementLine> Income, decimal TotalIncome, IReadOnlyList<StatementLine> Expenses,
    decimal TotalExpenses, decimal CostOfGoodsSold, decimal GrossProfit, decimal NetProfit);

/// <summary>
/// The balance sheet on a day: assets = liabilities + equity, where equity includes the profit not yet closed into it
/// (<see cref="Profit"/>: all income less all expenses up to the day).
/// </summary>
public sealed record BalanceSheet(
    DateOnly AsOf, string Currency, IReadOnlyList<StatementLine> Assets, decimal TotalAssets, IReadOnlyList<StatementLine> Liabilities,
    decimal TotalLiabilities, IReadOnlyList<StatementLine> Equity, decimal Profit, decimal TotalEquity, bool Balanced);

/// <summary>A posted line of the account (or of the header's accounts) with the balance after it.</summary>
public sealed record AccountLedgerLine(Guid EntryId, long? Number, DateOnly Date, string Description, string? Memo, decimal Debit, decimal Credit, decimal Balance);

/// <summary>One account's ledger for a period: the balance before it, every posted line, the balance after it (on the account's side).</summary>
/// <param name="Truncated">More lines than <see cref="AccountingReportService.MaxLedgerLines"/>: the first ones are shown; the totals count all.</param>
public sealed record AccountLedger(
    Guid AccountId, string Code, string Name, AccountType Type, DateOnly From, DateOnly To, string Currency, decimal Opening, IReadOnlyList<AccountLedgerLine> Lines,
    decimal TotalDebit, decimal TotalCredit, decimal Closing, bool Truncated);

/// <summary>Sales of a day or month from the books: what was sold net of discounts and returns, its cost and the tax on the sales.</summary>
public sealed record SalesRow(
    DateOnly Start, DateOnly End, int Invoices, decimal Sales, decimal Shipping, decimal Discounts, decimal Returns, decimal NetSales,
    decimal CostOfGoodsSold, decimal GrossProfit, decimal Tax);

public sealed record SalesReport(DateOnly From, DateOnly To, string Currency, ReportGrouping GroupBy, IReadOnlyList<SalesRow> Rows, SalesRow Total);

/// <summary>The tax payable account in a day or month: tax collected (credits), paid or settled (debits) and what is owed after it.</summary>
public sealed record TaxRow(DateOnly Start, DateOnly End, decimal Collected, decimal Paid, decimal Balance);

public sealed record TaxReport(
    DateOnly From, DateOnly To, string Currency, ReportGrouping GroupBy, decimal Opening, IReadOnlyList<TaxRow> Rows, decimal Collected, decimal Paid, decimal Closing);

/// <summary>An item in stock now at its average cost (null: no cost known, valued at 0).</summary>
public sealed record InventoryValueRow(Guid ItemId, long ProductNumber, string Name, string Sku, int Quantity, decimal? AverageCost, decimal Value);

/// <summary>The stock now at average cost, compared with the inventory account of the books.</summary>
public sealed record InventoryValueReport(
    string Currency, IReadOnlyList<InventoryValueRow> Rows, int Quantity, decimal Value, int WithoutCost, decimal LedgerBalance, decimal Difference);
