using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Accounting;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class LedgerServiceTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
    private readonly StoreOptions _store = new() { Locales = "fa,en", DefaultLocale = "fa", Currency = "EUR" };

    public void Dispose() => _database.Dispose();

    private static readonly DateOnly Day = new(2026, 12, 10);

    private LedgerService Service(AppDbContext db, StoreOptions? store = null) =>
        new(db, new FixedCurrentUser("acc-1"), Options.Create(store ?? _store), _database.Clock, TestStoreSettings.Time(_database.Clock));

    private async Task<Dictionary<string, Guid>> ChartAsync(AppDbContext db)
    {
        await Service(db).EnsureDefaultChartAsync();
        return await db.LedgerAccounts.ToDictionaryAsync(a => a.Code, a => a.Id);
    }

    private static SaveEntryRequest Entry(Guid debit, Guid credit, decimal amount, string text = "Owner pays in capital", DateOnly? date = null) =>
        new(date ?? Day, text, [new JournalLineInput(debit, amount, 0, null), new JournalLineInput(credit, 0, amount, "capital")]);

    [Fact]
    public async Task A_new_shop_gets_the_default_chart_in_its_language_once()
    {
        await using var db = _database.CreateContext();
        await Service(db).EnsureDefaultChartAsync();
        await Service(db).EnsureDefaultChartAsync();

        Assert.Equal(DefaultChart.Accounts.Count, await db.LedgerAccounts.CountAsync());
        var sales = await db.LedgerAccounts.SingleAsync(a => a.SystemRole == AccountRoles.Sales);
        Assert.Equal(("4100", "فروش کالا", AccountType.Income, true), (sales.Code, sales.Name, sales.Type, sales.IsPostable));
        Assert.True((await db.LedgerAccounts.SingleAsync(a => a.SystemRole == AccountRoles.SalesDiscounts)).IsContra);
        Assert.False((await db.LedgerAccounts.SingleAsync(a => a.Code == "4")).IsPostable);
        // Every automatic role is held by exactly one account.
        Assert.Equal(typeof(AccountRoles).GetFields().Length, await db.LedgerAccounts.CountAsync(a => a.SystemRole != null));
        Assert.Equal("Sales", DefaultChart.NameIn(DefaultChart.Accounts.Single(a => a.Code == "4100"), "en"));
        Assert.Equal("Sales", DefaultChart.NameIn(DefaultChart.Accounts.Single(a => a.Code == "4100"), "xx"));
    }

    [Fact]
    public async Task Accounts_sit_under_headers_of_their_kind_and_keep_what_was_booked()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var ledger = Service(db);

        var savings = (await ledger.CreateAccountAsync(new SaveAccountRequest("1111", " Savings account ", AccountType.Asset, chart["1"], true, true, false))).Value;
        Assert.Equal(AccountingErrors.CodeExists, (await ledger.CreateAccountAsync(new SaveAccountRequest("1111", "Twice", AccountType.Asset, chart["1"], true, true, false))).Error!.Code);
        // Under a header of the same kind only, never under a postable account or itself.
        Assert.Equal(AccountingErrors.ParentInvalid, (await ledger.CreateAccountAsync(new SaveAccountRequest("4900", "Odd", AccountType.Income, chart["1"], true, true, false))).Error!.Code);
        Assert.Equal(AccountingErrors.ParentInvalid, (await ledger.CreateAccountAsync(new SaveAccountRequest("1112", "Odd", AccountType.Asset, chart["1110"], true, true, false))).Error!.Code);
        Assert.Equal(AccountingErrors.ParentInvalid, (await ledger.UpdateAccountAsync(chart["1"], new SaveAccountRequest("1", "Assets", AccountType.Asset, chart["1"], false, true, false))).Error!.Code);

        // Once something is booked: the kind stays, the account stays postable, it cannot be deleted.
        var draft = (await ledger.CreateDraftAsync(Entry(savings, chart["3100"], 500))).Value;
        await ledger.PostDraftAsync(draft);
        Assert.Equal(AccountingErrors.AccountUsed, (await ledger.UpdateAccountAsync(savings, new SaveAccountRequest("1111", "Savings", AccountType.Expense, null, true, true, false))).Error!.Code);
        Assert.Equal(AccountingErrors.AccountUsed, (await ledger.UpdateAccountAsync(savings, new SaveAccountRequest("1111", "Savings", AccountType.Asset, chart["1"], false, true, false))).Error!.Code);
        Assert.Equal(AccountingErrors.AccountUsed, (await ledger.DeleteAccountAsync(savings)).Error!.Code);
        // Renaming and renumbering are fine.
        Assert.True((await ledger.UpdateAccountAsync(savings, new SaveAccountRequest("1115", "Savings (main)", AccountType.Asset, chart["1"], true, true, false))).IsSuccess);
        // The shop's own accounts stay and stay active.
        Assert.Equal(AccountingErrors.AccountSystem, (await ledger.DeleteAccountAsync(chart["4100"])).Error!.Code);
        Assert.Equal(AccountingErrors.AccountSystem,
            (await ledger.UpdateAccountAsync(chart["4100"], new SaveAccountRequest("4100", "Sales", AccountType.Income, chart["4"], true, false, false))).Error!.Code);

        var spare = (await ledger.CreateAccountAsync(new SaveAccountRequest("5600", "Spare", AccountType.Expense, chart["5"], true, true, false))).Value;
        Assert.True((await ledger.DeleteAccountAsync(spare)).Value);
        Assert.False(await db.LedgerAccounts.AnyAsync(a => a.Id == spare));
        // A deleted account's number can be used again.
        Assert.True((await ledger.CreateAccountAsync(new SaveAccountRequest("5600", "Spare again", AccountType.Expense, chart["5"], true, true, false))).IsSuccess);
    }

    [Fact]
    public async Task Drafts_change_freely_and_post_only_balanced_on_open_accounts_after_the_closed_period()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var ledger = Service(db);

        var id = (await ledger.CreateDraftAsync(new SaveEntryRequest(Day, "Capital", [new JournalLineInput(chart["1110"], 1000, 0, null), new JournalLineInput(chart["3100"], 0, 900, null)]))).Value;
        Assert.Equal(AccountingErrors.Unbalanced, (await ledger.PostDraftAsync(id)).Error!.Code);
        Assert.Equal(AccountingErrors.AccountNotPostable, (await ledger.UpdateDraftAsync(id, Entry(chart["1"], chart["3100"], 1000))).Error!.Code);
        Assert.Equal(AccountingErrors.LinesInvalid,
            (await ledger.UpdateDraftAsync(id, new SaveEntryRequest(Day, "x", [new JournalLineInput(chart["1110"], 10, 10, null), new JournalLineInput(chart["3100"], 0, 10, null)]))).Error!.Code);
        Assert.True((await ledger.UpdateDraftAsync(id, Entry(chart["1110"], chart["3100"], 1000))).IsSuccess);
        Assert.Equal(2, await db.JournalLines.CountAsync(l => l.EntryId == id));

        // A closed period refuses the date.
        await ledger.SaveSettingsAsync(new SaveAccountingSettingsRequest(new DateOnly(2026, 12, 10)));
        Assert.Equal(AccountingErrors.DateLocked, (await ledger.PostDraftAsync(id)).Error!.Code);
        await ledger.SaveSettingsAsync(new SaveAccountingSettingsRequest(new DateOnly(2026, 11, 30)));
        Assert.Equal(new DateOnly(2026, 11, 30), (await ledger.SettingsAsync()).LockedUntil);

        Assert.Equal(1, (await ledger.PostDraftAsync(id)).Value);
        var second = (await ledger.CreateDraftAsync(Entry(chart["1100"], chart["1110"], 200, "Cash withdrawn"))).Value;
        Assert.Equal(2, (await ledger.PostDraftAsync(second)).Value);

        // Posted entries never change.
        Assert.Equal(AccountingErrors.NotDraft, (await ledger.UpdateDraftAsync(id, Entry(chart["1110"], chart["3100"], 1))).Error!.Code);
        Assert.Equal(AccountingErrors.NotDraft, (await ledger.DeleteDraftAsync(id)).Error!.Code);
        Assert.Equal(AccountingErrors.NotDraft, (await ledger.PostDraftAsync(id)).Error!.Code);
        var view = (await ledger.GetEntryAsync(id))!;
        Assert.Equal((1L, JournalEntryStatus.Posted, 1000m, false, true), (view.Number, view.Status, view.Total, view.CanEdit, view.CanReverse));
        Assert.Equal(("1110", 1000m, "capital"), (view.Lines[0].AccountCode, view.Lines[0].Debit, view.Lines[1].Memo));

        // An inactive account takes nothing new.
        var cash = await db.LedgerAccounts.SingleAsync(a => a.Code == "1100");
        var draft = (await ledger.CreateDraftAsync(Entry(chart["1100"], chart["3100"], 5))).Value;
        await ledger.UpdateAccountAsync(cash.Id, new SaveAccountRequest("1100", cash.Name, cash.Type, cash.ParentId, true, false, false));
        Assert.Equal(AccountingErrors.AccountSystem, (await ledger.UpdateAccountAsync(cash.Id, new SaveAccountRequest("1100", cash.Name, cash.Type, cash.ParentId, true, false, false))).Error!.Code);
        Assert.True((await ledger.DeleteDraftAsync(draft)).Value);
        Assert.Null(await ledger.GetEntryAsync(draft));
    }

    [Fact]
    public async Task A_mistake_is_undone_by_one_reversing_entry()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var ledger = Service(db);
        var id = (await ledger.CreateDraftAsync(Entry(chart["1110"], chart["3100"], 1000))).Value;
        await ledger.PostDraftAsync(id);

        Assert.Equal(AccountingErrors.DateLocked, (await ledger.ReverseAsync(id, new ReverseEntryRequest(Day.AddDays(-1), null))).Error!.Code);
        Assert.Equal(2, (await ledger.ReverseAsync(id, new ReverseEntryRequest(null, "wrong account"))).Value);
        Assert.Equal(AccountingErrors.AlreadyReversed, (await ledger.ReverseAsync(id, new ReverseEntryRequest(null, null))).Error!.Code);

        var original = (await ledger.GetEntryAsync(id))!;
        Assert.Equal((2L, false), (original.ReversedByNumber, original.CanReverse));
        var reversal = (await ledger.GetEntryAsync(original.ReversedById!.Value))!;
        Assert.Equal(("Reversal of #1: wrong account", new DateOnly(2026, 12, 15), 1L), (reversal.Description, reversal.Date, reversal.ReversesNumber));
        Assert.Equal((0m, 1000m), (reversal.Lines[0].Debit, reversal.Lines[0].Credit));
        // A reversal itself is not reversed again.
        Assert.Equal(AccountingErrors.AlreadyReversed, (await ledger.ReverseAsync(reversal.Id, new ReverseEntryRequest(null, null))).Error!.Code);
        // Together they leave nothing.
        Assert.DoesNotContain((await ledger.TrialBalanceAsync()).Rows, r => r.DebitBalance != 0 || r.CreditBalance != 0);
    }

    [Fact]
    public async Task The_shops_own_entries_are_booked_once_by_role()
    {
        await using var db = _database.CreateContext();
        await ChartAsync(db);
        var ledger = Service(db);
        var sale = new AutomaticEntry("order:1001:paid", Day, "Order 1001",
        [
            new AutomaticLine(AccountRoles.Gateways, 121, 0, Currency: "USD", CurrencyAmount: 130.68m, ExchangeRate: 1.08m),
            new AutomaticLine(AccountRoles.Sales, 0, 100),
            new AutomaticLine(AccountRoles.ShippingIncome, 0, 0),
            new AutomaticLine(AccountRoles.TaxPayable, 0, 21),
        ]);

        Assert.Equal(1, (await ledger.PostAutomaticAsync(sale)).Value);
        Assert.Equal(1, (await ledger.PostAutomaticAsync(sale)).Value);
        Assert.Equal(1, await db.JournalEntries.CountAsync());
        var view = (await ledger.GetEntryAsync(await db.JournalEntries.Select(e => e.Id).SingleAsync()))!;
        // Lines without an amount are left out; another currency is kept beside the base amount.
        Assert.Equal(3, view.Lines.Count);
        Assert.Equal(("1120", "USD", 130.68m), (view.Lines[0].AccountCode, view.Lines[0].Currency, view.Lines[0].CurrencyAmount));
        Assert.True(view.Automatic);
        Assert.False(view.CanEdit);

        Assert.Equal(AccountingErrors.Unbalanced,
            (await ledger.PostAutomaticAsync(sale with { SourceKey = "x", Lines = [new AutomaticLine(AccountRoles.Cash, 5, 0), new AutomaticLine(AccountRoles.Sales, 0, 4)] })).Error!.Code);
        Assert.Equal(AccountingErrors.AccountNotFound,
            (await ledger.PostAutomaticAsync(sale with { SourceKey = "y", Lines = [new AutomaticLine("nope", 5, 0), new AutomaticLine(AccountRoles.Sales, 0, 5)] })).Error!.Code);

        // A date in a closed period moves to the first open day.
        await ledger.SaveSettingsAsync(new SaveAccountingSettingsRequest(new DateOnly(2026, 12, 12)));
        await ledger.PostAutomaticAsync(sale with { SourceKey = "order:1002:paid" });
        Assert.Equal(new DateOnly(2026, 12, 13), Ledger.ToDate(await db.JournalEntries.Where(e => e.SourceKey == "order:1002:paid").Select(e => e.Date).SingleAsync()));
    }

    [Fact]
    public async Task Balances_follow_each_side_and_the_trial_balance_balances()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var ledger = Service(db);
        await ledger.PostAutomaticAsync(new AutomaticEntry("a", Day, "Sale", [new(AccountRoles.Bank, 110, 0), new(AccountRoles.SalesDiscounts, 10, 0), new(AccountRoles.Sales, 0, 120)]));
        await ledger.PostAutomaticAsync(new AutomaticEntry("b", Day.AddDays(3), "Rent", [new(AccountRoles.GeneralExpenses, 30, 0), new(AccountRoles.Bank, 0, 30)]));
        var draft = (await ledger.CreateDraftAsync(Entry(chart["1110"], chart["3100"], 999))).Value;

        var accounts = (await ledger.AccountsAsync()).ToList();
        AccountView Of(string code) => accounts.Single(a => a.Code == code);
        Assert.Equal((80m, 120m, 10m, 30m), (Of("1110").Balance, Of("4100").Balance, Of("4300").Balance, Of("5400").Balance));
        // Headers add up their children; the tree keeps its order with depths.
        Assert.Equal((80m, 0), (Of("1").Balance, Of("1").Depth));
        Assert.Equal((1, accounts.IndexOf(Of("1")) + 1), (Of("1100").Depth, accounts.IndexOf(Of("1100"))));
        // As of a date.
        Assert.Equal(110m, (await ledger.AccountsAsync(Day)).Single(a => a.Code == "1110").Balance);

        var trial = await ledger.TrialBalanceAsync();
        // Debit balances 80 + 10 + 30 = credit balance 120 (the draft is not in the books).
        Assert.Equal((120m, 120m, "EUR"), (trial.TotalDebit, trial.TotalCredit, trial.Currency));
        Assert.Equal(["1110", "4100", "4300", "5400"], trial.Rows.Select(r => r.Code));
        Assert.Equal(1, (await ledger.TrialBalanceAsync(Day)).Rows.Count(r => r.Code == "1110" && r.DebitBalance == 110));
        Assert.DoesNotContain(trial.Rows, r => r.DebitBalance == 999);
        _ = draft;
    }

    [Fact]
    public async Task The_journal_lists_drafts_first_and_filters()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var ledger = Service(db);
        await ledger.PostAutomaticAsync(new AutomaticEntry("order:1001:paid", Day, "Order 1001", [new(AccountRoles.Bank, 50, 0), new(AccountRoles.Sales, 0, 50)]));
        await ledger.PostAutomaticAsync(new AutomaticEntry("order:1002:paid", Day.AddDays(1), "Order 1002", [new(AccountRoles.Cash, 20, 0), new(AccountRoles.Sales, 0, 20)]));
        await ledger.CreateDraftAsync(Entry(chart["1110"], chart["3100"], 5, "Draft capital"));

        var all = await ledger.ListEntriesAsync(new EntryListQuery(null, null, null, null, null));
        Assert.Equal(["Draft capital", "Order 1002", "Order 1001"], all.Items.Select(e => e.Description));
        Assert.Equal((3, 20m, true), (all.Total, all.Items[1].Total, all.Items[1].Automatic));
        Assert.Equal(["Order 1001"], (await ledger.ListEntriesAsync(new EntryListQuery(null, null, chart["1110"], null, JournalEntryStatus.Posted))).Items.Select(e => e.Description));
        Assert.Equal(["Order 1002"], (await ledger.ListEntriesAsync(new EntryListQuery(Day.AddDays(1), null, null, null, null))).Items.Select(e => e.Description));
        Assert.Equal(["Order 1001"], (await ledger.ListEntriesAsync(new EntryListQuery(null, null, null, "1", null))).Items.Select(e => e.Description));
        Assert.Equal(["Order 1002"], (await ledger.ListEntriesAsync(new EntryListQuery(null, null, null, "order:1002", null))).Items.Select(e => e.Description));
    }
}

public sealed class LedgerRulesTests
{
    [Theory]
    [InlineData(10, 0, true)]
    [InlineData(0, 10, true)]
    [InlineData(10, 10, false)]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(1.005, 0, false)]
    public void A_line_is_one_side_with_two_decimals(double debit, double credit, bool valid) =>
        Assert.Equal(valid, Ledger.IsValidAmounts((decimal)debit, (decimal)credit));

    [Fact]
    public void Entries_balance_and_accounts_grow_on_their_side()
    {
        Assert.True(Ledger.IsBalanced([(10m, 0m), (0m, 4m), (0m, 6m)]));
        Assert.False(Ledger.IsBalanced([(10m, 0m), (0m, 9m)]));
        Assert.False(Ledger.IsBalanced([(0m, 0m), (0m, 0m)]));
        Assert.Equal(5m, Ledger.Balance(AccountType.Asset, false, 10, 5));
        Assert.Equal(5m, Ledger.Balance(AccountType.Income, false, 5, 10));
        Assert.Equal(5m, Ledger.Balance(AccountType.Income, true, 10, 5));
        Assert.True(Ledger.IsDebitSide(AccountType.Expense, false));
        Assert.Equal(new DateOnly(2026, 12, 1), Ledger.ToDate(Ledger.ToUtc(new DateOnly(2026, 12, 1))));
    }
}
