using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MiniExcelLibs;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Common;
using OnlineShop.Application.Inventory;
using OnlineShop.Domain.Accounting;
using OnlineShop.Domain.Inventory;
using OnlineShop.Infrastructure.Accounting;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class AccountingReportTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
    private readonly StoreOptions _store = new() { Locales = "fa,en", DefaultLocale = "en", Currency = "EUR" };

    private static readonly DateOnly November5 = new(2026, 11, 5);
    private static readonly DateOnly December3 = new(2026, 12, 3);
    private static readonly DateOnly December10 = new(2026, 12, 10);
    private static readonly ReportQuery December = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15));

    public void Dispose() => _database.Dispose();

    private LedgerService Ledger(AppDbContext db) => new(db, new FixedCurrentUser("acc-1"), Options.Create(_store), _database.Clock, TestStoreSettings.Time(_database.Clock));

    private AccountingReportService Reports(AppDbContext db) => new(db, Options.Create(_store), TestStoreSettings.Time(_database.Clock));

    /// <summary>
    /// Capital and a purchase in November; in December two sales (one with shipping, one with a discount), a refund,
    /// an expense and a tax payment.
    /// </summary>
    private async Task BooksAsync(AppDbContext db)
    {
        var ledger = Ledger(db);
        await ledger.EnsureDefaultChartAsync();
        async Task Book(string key, DateOnly day, string? source, params AutomaticLine[] lines) =>
            Assert.True((await ledger.PostAutomaticAsync(new AutomaticEntry(key, day, key, lines, source, source is null ? null : Guid.NewGuid()))).IsSuccess);

        await Book("capital", November5, null, new(AccountRoles.Bank, 1000, 0), new(AccountRoles.Capital, 0, 1000));
        await Book("purchase", November5, EntrySources.Stock, new(AccountRoles.Inventory, 200, 0), new(AccountRoles.Payable, 0, 200));
        await Book("sale-1", December3, EntrySources.Sale,
            new(AccountRoles.Gateways, 121, 0), new(AccountRoles.Sales, 0, 100), new(AccountRoles.ShippingIncome, 0, 10), new(AccountRoles.TaxPayable, 0, 11),
            new(AccountRoles.CostOfGoodsSold, 40, 0), new(AccountRoles.Inventory, 0, 40));
        await Book("sale-2", December10, EntrySources.Sale,
            new(AccountRoles.Gateways, 55, 0), new(AccountRoles.SalesDiscounts, 5, 0), new(AccountRoles.Sales, 0, 50), new(AccountRoles.TaxPayable, 0, 10),
            new(AccountRoles.CostOfGoodsSold, 20, 0), new(AccountRoles.Inventory, 0, 20));
        await Book("refund", December10, EntrySources.Refund, new(AccountRoles.SalesReturns, 30, 0), new(AccountRoles.Gateways, 0, 30));
        await Book("rent", December10, null, new(AccountRoles.GeneralExpenses, 15, 0), new(AccountRoles.Bank, 0, 15));
        await Book("tax-paid", December10, null, new(AccountRoles.TaxPayable, 11, 0), new(AccountRoles.Bank, 0, 11));
    }

    [Fact]
    public async Task Profit_and_loss_nets_income_and_shows_gross_and_net_profit()
    {
        await using var db = _database.CreateContext();
        await BooksAsync(db);

        var report = (await Reports(db).ProfitAndLossAsync(December)).Value;
        Assert.Equal([("4", 0, 125m), ("4100", 1, 150m), ("4200", 1, 10m), ("4300", 1, -5m), ("4400", 1, -30m)],
            report.Income.Select(l => (l.Code, l.Depth, l.Amount)));
        Assert.True(report.Income[0].IsHeader);
        Assert.Equal([("5", 75m), ("5100", 60m), ("5400", 15m)], report.Expenses.Select(l => (l.Code, l.Amount)));
        Assert.Equal((125m, 75m, 60m, 65m, 50m, "EUR"), (report.TotalIncome, report.TotalExpenses, report.CostOfGoodsSold, report.GrossProfit, report.NetProfit, report.Currency));

        // November had neither income nor expenses.
        var november = (await Reports(db).ProfitAndLossAsync(new ReportQuery(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)))).Value;
        Assert.Empty(november.Income);
        Assert.Equal(0, november.NetProfit);
        // By default: this month up to today.
        var current = (await Reports(db).ProfitAndLossAsync(new ReportQuery())).Value;
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15), 50m), (current.From, current.To, current.NetProfit));
        Assert.Equal(AccountingErrors.PeriodInvalid, (await Reports(db).ProfitAndLossAsync(new ReportQuery(December10, December3))).Error!.Code);
    }

    [Fact]
    public async Task The_balance_sheet_balances_with_the_profit_in_equity()
    {
        await using var db = _database.CreateContext();
        await BooksAsync(db);

        var sheet = await Reports(db).BalanceSheetAsync();
        Assert.Equal([("1", 1260m), ("1110", 974m), ("1120", 146m), ("1300", 140m)], sheet.Assets.Select(l => (l.Code, l.Amount)));
        Assert.Equal([("2", 210m), ("2100", 200m), ("2200", 10m)], sheet.Liabilities.Select(l => (l.Code, l.Amount)));
        Assert.Equal((1260m, 210m, 50m, 1050m, true), (sheet.TotalAssets, sheet.TotalLiabilities, sheet.Profit, sheet.TotalEquity, sheet.Balanced));

        var early = await Reports(db).BalanceSheetAsync(November5);
        Assert.Equal((1200m, 200m, 0m, 1000m, true), (early.TotalAssets, early.TotalLiabilities, early.Profit, early.TotalEquity, early.Balanced));
    }

    [Fact]
    public async Task An_accounts_ledger_runs_from_its_opening_balance()
    {
        await using var db = _database.CreateContext();
        await BooksAsync(db);
        var accounts = await db.LedgerAccounts.ToDictionaryAsync(a => a.Code, a => a.Id);

        var bank = (await Reports(db).LedgerAsync(accounts["1110"], December)).Value;
        Assert.Equal((1000m, 0m, 26m, 974m, false), (bank.Opening, bank.TotalDebit, bank.TotalCredit, bank.Closing, bank.Truncated));
        Assert.Equal([("rent", 15m, 985m), ("tax-paid", 11m, 974m)], bank.Lines.Select(l => (l.Description, l.Credit, l.Balance)));
        Assert.All(bank.Lines, l => Assert.NotNull(l.Number));

        // A liability grows with credits; a header covers its accounts.
        var tax = (await Reports(db).LedgerAsync(accounts["2200"], December)).Value;
        Assert.Equal([11m, 21m, 10m], tax.Lines.Select(l => l.Balance));
        var assets = (await Reports(db).LedgerAsync(accounts["1"], new ReportQuery(November5, December10))).Value;
        Assert.Equal((0m, 1260m), (assets.Opening, assets.Closing));

        Assert.Equal(AccountingErrors.AccountNotFound, (await Reports(db).LedgerAsync(Guid.NewGuid(), December)).Error!.Code);
    }

    [Fact]
    public async Task Sales_and_tax_come_by_month_or_day()
    {
        await using var db = _database.CreateContext();
        await BooksAsync(db);

        var monthly = (await Reports(db).SalesAsync(new ReportQuery(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 15)))).Value;
        var row = Assert.Single(monthly.Rows);
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), (row.Start, row.End));
        Assert.Equal((2, 150m, 10m, 5m, 30m, 125m, 60m, 65m, 21m),
            (row.Invoices, row.Sales, row.Shipping, row.Discounts, row.Returns, row.NetSales, row.CostOfGoodsSold, row.GrossProfit, row.Tax));
        Assert.Equal(row with { Start = monthly.From, End = monthly.To }, monthly.Total);

        var daily = (await Reports(db).SalesAsync(December with { GroupBy = ReportGrouping.Day })).Value;
        Assert.Equal([(December3, 1, 110m, 11m), (December10, 1, 15m, 10m)], daily.Rows.Select(r => (r.Start, r.Invoices, r.NetSales, r.Tax)));

        // A Persian reader's month: Azar 1405 runs from 22 November to 21 December.
        var persian = (await Reports(db).SalesAsync(new ReportQuery(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 15)), "fa")).Value;
        Assert.Equal((new DateOnly(2026, 11, 22), new DateOnly(2026, 12, 21)), (persian.Rows.Single().Start, persian.Rows.Single().End));

        var tax = (await Reports(db).TaxAsync(December)).Value;
        Assert.Equal((0m, 21m, 11m, 10m), (tax.Opening, tax.Collected, tax.Paid, tax.Closing));
        Assert.Equal((21m, 11m, 10m), (tax.Rows.Single().Collected, tax.Rows.Single().Paid, tax.Rows.Single().Balance));
        var later = (await Reports(db).TaxAsync(new ReportQuery(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 15)))).Value;
        Assert.Equal((10m, 10m), (later.Opening, later.Closing));
        Assert.Empty(later.Rows);
    }

    [Fact]
    public async Task The_stock_is_valued_at_average_cost_against_the_books()
    {
        await using var db = _database.CreateContext();
        await BooksAsync(db);
        var costed = await TestData.SaveProductAsync(db, "COST-1");
        var uncosted = await TestData.SaveProductAsync(db, "FREE-1");
        await TestData.SaveProductAsync(db, "NONE-1");
        var stock = TestLedger.For(db, _store);
        var warehouse = await stock.DefaultWarehouseIdAsync();
        await stock.PostAsync(warehouse, new StockItem(costed.Id, null), StockMovementKind.Receipt, 4, "PR-1", unitCost: 12.5m);
        await stock.PostAsync(warehouse, new StockItem(uncosted.Id, null), StockMovementKind.Receipt, 3, "R-1");

        var report = await Reports(db).InventoryValueAsync();
        Assert.Equal([("COST-1", 4, 12.5m, 50m), ("FREE-1", 3, (decimal?)null, 0m)], report.Rows.Select(r => (r.Sku, r.Quantity, r.AverageCost, r.Value)));
        Assert.Equal((7, 50m, 1, 140m, -90m), (report.Quantity, report.Value, report.WithoutCost, report.LedgerBalance, report.Difference));
    }

    [Fact]
    public async Task Reports_become_spreadsheets_in_the_readers_language()
    {
        await using var db = _database.CreateContext();
        await BooksAsync(db);
        var export = new ReportExport(Reports(db), new XlsxReportWorkbook(), Options.Create(_store));

        var file = (await export.ExportAsync(ReportExport.SalesKey, December, "en")).Value;
        Assert.Equal(("sales.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"), (file.FileName, file.ContentType));
        using var stream = new MemoryStream(file.Content);
        var rows = stream.Query(useHeaderRow: true).Cast<IDictionary<string, object?>>().ToList();
        Assert.Equal(["2026-12", "Total"], rows.Select(r => r["Period"]));
        Assert.Equal(125d, Convert.ToDouble(rows[0]["Net sales"], System.Globalization.CultureInfo.InvariantCulture));

        foreach (var key in new[] { ReportExport.ProfitLossKey, ReportExport.BalanceSheetKey, ReportExport.TaxKey, ReportExport.InventoryKey })
            Assert.True((await export.ExportAsync(key, December, "fa")).IsSuccess, key);
        var bank = await db.LedgerAccounts.Where(a => a.Code == "1110").Select(a => a.Id).SingleAsync();
        Assert.True((await export.ExportAsync(ReportExport.LedgerKey, December with { AccountId = bank }, "de")).IsSuccess);
        Assert.Equal(AccountingErrors.AccountNotFound, (await export.ExportAsync(ReportExport.LedgerKey, December, "en")).Error!.Code);
        Assert.Equal(AccountingErrors.ReportUnknown, (await export.ExportAsync("odd", December, "en")).Error!.Code);
        Assert.Equal(AccountingErrors.PeriodInvalid, (await export.ExportAsync(ReportExport.SalesKey, new ReportQuery(December10, December3), "en")).Error!.Code);
    }

    [Fact]
    public void Sheets_list_statements_with_totals()
    {
        var pl = new ProfitAndLoss(December3, December10, "EUR",
            [new StatementLine(Guid.NewGuid(), "4", "Income", 0, true, 100), new StatementLine(Guid.NewGuid(), "4100", "Sales", 1, false, 100)], 100,
            [new StatementLine(Guid.NewGuid(), "5100", "Cost", 0, false, 30)], 30, 30, 70, 70);
        var sheet = ReportExport.ProfitLossSheet(pl, "fa");
        Assert.Equal(["کد", "حساب", "مبلغ"], sheet.Headers);
        Assert.Equal(["درآمدها", "Income", "  Sales", "جمع درآمدها", "بهای تمام‌شدهٔ کالای فروش‌رفته", "سود ناخالص", "هزینه‌ها", "Cost", "جمع هزینه‌ها", "سود (زیان) خالص"],
            sheet.Rows.Select(r => r[1]));
        Assert.Equal(70m, sheet.Rows[^1][2]);

        var tax = ReportExport.TaxSheet(new TaxReport(December3, December10, "EUR", ReportGrouping.Day, 5, [new TaxRow(December3, December3, 2, 1, 6)], 2, 1, 6), "fa");
        Assert.Equal(["ماندهٔ اول دوره", "1405/09/12", "جمع"], tax.Rows.Select(r => r[0]));
    }
}

public sealed class ReportPeriodsTests
{
    [Fact]
    public void Months_follow_the_readers_calendar()
    {
        var day = new DateOnly(2026, 12, 15);
        Assert.Equal(new DateOnly(2026, 12, 1), ReportPeriods.MonthStart(day, "en"));
        Assert.Equal(new DateOnly(2026, 11, 22), ReportPeriods.MonthStart(day, "fa"));
        Assert.Equal((new DateOnly(2026, 11, 22), new DateOnly(2026, 12, 21)), ReportPeriods.Bucket(day, "fa", ReportGrouping.Month));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), ReportPeriods.Bucket(day, "de", ReportGrouping.Month));
        Assert.Equal((day, day), ReportPeriods.Bucket(day, "fa", ReportGrouping.Day));
        // Esfand ends the Persian year.
        Assert.Equal((new DateOnly(2027, 2, 20), new DateOnly(2027, 3, 20)), ReportPeriods.Bucket(new DateOnly(2027, 3, 1), "fa", ReportGrouping.Month));
    }

    [Fact]
    public void Labels_use_latin_digits()
    {
        var day = new DateOnly(2026, 12, 15);
        Assert.Equal("1405/09/24", ReportPeriods.DayLabel(day, "fa"));
        Assert.Equal("2026-12-15", ReportPeriods.DayLabel(day, "ar"));
        Assert.Equal("1405/09", ReportPeriods.Label(new DateOnly(2026, 11, 22), "fa", ReportGrouping.Month));
        Assert.Equal("2026-12", ReportPeriods.Label(day, "en", ReportGrouping.Month));
        Assert.Equal("2026-12-15", ReportPeriods.Label(day, "en", ReportGrouping.Day));
    }

    [Fact]
    public void Every_report_word_has_five_languages()
    {
        Assert.All(ReportTexts.Keys, k => Assert.Equal(5, ReportTexts.LanguageCount(k)));
        Assert.Equal("Bilanz", ReportTexts.Get(ReportTexts.BalanceSheet, "de"));
        Assert.Equal("Balance sheet", ReportTexts.Get(ReportTexts.BalanceSheet, "xx"));
        Assert.Equal("odd", ReportTexts.Get("odd", "en"));
    }

    [Fact]
    public void Sheet_names_and_headers_suit_excel()
    {
        Assert.Equal("1110 Bank Main", XlsxReportWorkbook.SheetName("1110 Bank: [Main]"));
        Assert.Equal(31, XlsxReportWorkbook.SheetName(new string('x', 40)).Length);
        Assert.Equal("report", XlsxReportWorkbook.SheetName("/?*"));
        Assert.Equal(["A", "B", "A (2)", "A (3)"], XlsxReportWorkbook.UniqueHeaders(["A", "B", "A", "A"]));
    }
}
