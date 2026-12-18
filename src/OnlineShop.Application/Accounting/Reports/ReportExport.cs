using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog.Transfer;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Accounting;

/// <summary>A spreadsheet of one report: column headers and rows of text and numbers (numbers stay numbers).</summary>
public sealed record ReportSheet(string Name, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows);

/// <summary>Writes a report sheet as an Excel workbook.</summary>
public interface IReportWorkbook
{
    string ContentType { get; }

    /// <summary>The sheet as an XLSX file.</summary>
    byte[] Write(ReportSheet sheet);
}

/// <summary>The reports as Excel files, in the reader's language and calendar (<see cref="ReportTexts"/>, <see cref="ReportPeriods"/>).</summary>
public sealed class ReportExport(AccountingReportService reports, IReportWorkbook workbook, IOptions<StoreOptions> store)
{
    public const string ProfitLossKey = "profit-loss";
    public const string BalanceSheetKey = "balance-sheet";
    public const string LedgerKey = "ledger";
    public const string SalesKey = "sales";
    public const string TaxKey = "tax";
    public const string InventoryKey = "inventory";

    /// <summary>Runs the report named by <paramref name="report"/> and returns it as a spreadsheet with headers in the locale.</summary>
    public async Task<Result<ExportFile>> ExportAsync(string report, ReportQuery query, string? locale, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var language = store.Value.ContentLocale(locale);
        Result<ReportSheet> sheet = report switch
        {
            ProfitLossKey => Map(await reports.ProfitAndLossAsync(query, language, cancellationToken), r => ProfitLossSheet(r, language)),
            BalanceSheetKey => BalanceSheetSheet(await reports.BalanceSheetAsync(query.AsOf, cancellationToken), language),
            LedgerKey => query.AccountId is { } id
                ? Map(await reports.LedgerAsync(id, query, language, cancellationToken), r => LedgerSheet(r, language))
                : AppError.NotFound(AccountingErrors.AccountNotFound, "Choose an account."),
            SalesKey => Map(await reports.SalesAsync(query, language, cancellationToken), r => SalesSheet(r, language)),
            TaxKey => Map(await reports.TaxAsync(query, language, cancellationToken), r => TaxSheet(r, language)),
            InventoryKey => InventorySheet(await reports.InventoryValueAsync(language, cancellationToken), language),
            _ => AppError.NotFound(AccountingErrors.ReportUnknown, "Unknown report."),
        };
        if (!sheet.IsSuccess)
            return sheet.Error!;
        return new ExportFile(workbook.Write(sheet.Value), workbook.ContentType, $"{report}.xlsx");
    }

    private static Result<ReportSheet> Map<T>(Result<T> result, Func<T, ReportSheet> sheet) => result.IsSuccess ? sheet(result.Value) : result.Error!;

    private static string T(string key, string locale) => ReportTexts.Get(key, locale);

    private static string Indent(StatementLine line) => new string(' ', line.Depth * 2) + line.Name;

    private static IEnumerable<IReadOnlyList<object?>> Section(string title, IReadOnlyList<StatementLine> lines, string total, decimal amount, string locale) =>
        [
            ["", T(title, locale), null],
            .. lines.Select(l => (IReadOnlyList<object?>)[l.Code, Indent(l), l.Amount]),
            ["", T(total, locale), amount],
        ];

    /// <summary>The rows of a report as written to the spreadsheet (the sheets below follow the report pages).</summary>
    public static ReportSheet ProfitLossSheet(ProfitAndLoss report, string locale)
    {
        ArgumentNullException.ThrowIfNull(report);
        List<IReadOnlyList<object?>> rows =
        [
            .. Section(ReportTexts.Income, report.Income, ReportTexts.TotalIncome, report.TotalIncome, locale),
            ["", T(ReportTexts.CostOfGoodsSold, locale), report.CostOfGoodsSold],
            ["", T(ReportTexts.GrossProfit, locale), report.GrossProfit],
            .. Section(ReportTexts.Expenses, report.Expenses, ReportTexts.TotalExpenses, report.TotalExpenses, locale),
            ["", T(ReportTexts.NetProfit, locale), report.NetProfit],
        ];
        return new ReportSheet(T(ReportTexts.ProfitLoss, locale), [T(ReportTexts.Code, locale), T(ReportTexts.Account, locale), T(ReportTexts.Amount, locale)], rows);
    }

    public static ReportSheet BalanceSheetSheet(BalanceSheet report, string locale)
    {
        ArgumentNullException.ThrowIfNull(report);
        List<IReadOnlyList<object?>> rows =
        [
            .. Section(ReportTexts.Assets, report.Assets, ReportTexts.TotalAssets, report.TotalAssets, locale),
            .. Section(ReportTexts.Liabilities, report.Liabilities, ReportTexts.TotalLiabilities, report.TotalLiabilities, locale),
            ["", T(ReportTexts.Equity, locale), null],
            .. report.Equity.Select(l => (IReadOnlyList<object?>)[l.Code, Indent(l), l.Amount]),
            ["", T(ReportTexts.Profit, locale), report.Profit],
            ["", T(ReportTexts.TotalEquity, locale), report.TotalEquity],
        ];
        return new ReportSheet(T(ReportTexts.BalanceSheet, locale), [T(ReportTexts.Code, locale), T(ReportTexts.Account, locale), T(ReportTexts.Amount, locale)], rows);
    }

    public static ReportSheet LedgerSheet(AccountLedger report, string locale)
    {
        ArgumentNullException.ThrowIfNull(report);
        List<IReadOnlyList<object?>> rows =
        [
            [ReportPeriods.DayLabel(report.From, locale), null, T(ReportTexts.Opening, locale), "", null, null, report.Opening],
            .. report.Lines.Select(l => (IReadOnlyList<object?>)[ReportPeriods.DayLabel(l.Date, locale), l.Number, l.Description, l.Memo ?? "", l.Debit, l.Credit, l.Balance]),
            [ReportPeriods.DayLabel(report.To, locale), null, T(ReportTexts.Closing, locale), "", report.TotalDebit, report.TotalCredit, report.Closing],
        ];
        string[] headers = [T(ReportTexts.Date, locale), T(ReportTexts.Number, locale), T(ReportTexts.Description, locale), T(ReportTexts.Memo, locale),
            T(ReportTexts.Debit, locale), T(ReportTexts.Credit, locale), T(ReportTexts.Balance, locale)];
        return new ReportSheet($"{report.Code} {report.Name}", headers, rows);
    }

    public static ReportSheet SalesSheet(SalesReport report, string locale)
    {
        ArgumentNullException.ThrowIfNull(report);
        IReadOnlyList<object?> Row(object label, SalesRow r) =>
            [label, r.Invoices, r.Sales, r.Shipping, r.Discounts, r.Returns, r.NetSales, r.CostOfGoodsSold, r.GrossProfit, r.Tax];
        List<IReadOnlyList<object?>> rows =
        [
            .. report.Rows.Select(r => Row(ReportPeriods.Label(r.Start, locale, report.GroupBy), r)),
            Row(T(ReportTexts.Total, locale), report.Total),
        ];
        string[] headers = [T(ReportTexts.Period, locale), T(ReportTexts.Invoices, locale), T(ReportTexts.Sales, locale), T(ReportTexts.Shipping, locale),
            T(ReportTexts.Discounts, locale), T(ReportTexts.Returns, locale), T(ReportTexts.NetSales, locale), T(ReportTexts.CostOfGoodsSold, locale),
            T(ReportTexts.GrossProfit, locale), T(ReportTexts.Tax, locale)];
        return new ReportSheet(T(ReportTexts.Sales, locale), headers, rows);
    }

    public static ReportSheet TaxSheet(TaxReport report, string locale)
    {
        ArgumentNullException.ThrowIfNull(report);
        List<IReadOnlyList<object?>> rows =
        [
            [T(ReportTexts.Opening, locale), null, null, report.Opening],
            .. report.Rows.Select(r => (IReadOnlyList<object?>)[ReportPeriods.Label(r.Start, locale, report.GroupBy), r.Collected, r.Paid, r.Balance]),
            [T(ReportTexts.Total, locale), report.Collected, report.Paid, report.Closing],
        ];
        string[] headers = [T(ReportTexts.Period, locale), T(ReportTexts.Collected, locale), T(ReportTexts.Paid, locale), T(ReportTexts.Balance, locale)];
        return new ReportSheet(T(ReportTexts.Tax, locale), headers, rows);
    }

    public static ReportSheet InventorySheet(InventoryValueReport report, string locale)
    {
        ArgumentNullException.ThrowIfNull(report);
        List<IReadOnlyList<object?>> rows =
        [
            .. report.Rows.Select(r => (IReadOnlyList<object?>)[r.ProductNumber, r.Name, r.Sku, r.Quantity, r.AverageCost, r.Value]),
            [null, T(ReportTexts.Total, locale), "", report.Quantity, null, report.Value],
            [null, T(ReportTexts.LedgerBalance, locale), "", null, null, report.LedgerBalance],
            [null, T(ReportTexts.Difference, locale), "", null, null, report.Difference],
        ];
        string[] headers = [T(ReportTexts.Product, locale), T(ReportTexts.Name, locale), T(ReportTexts.Sku, locale), T(ReportTexts.Quantity, locale),
            T(ReportTexts.AverageCost, locale), T(ReportTexts.Value, locale)];
        return new ReportSheet(T(ReportTexts.Inventory, locale), headers, rows);
    }
}
