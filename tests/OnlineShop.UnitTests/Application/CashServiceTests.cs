using FluentValidation.TestHelper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Accounting;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class CashServiceTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
    private readonly StoreOptions _store = new() { Locales = "fa,en", DefaultLocale = "en", Currency = "EUR" };

    public void Dispose() => _database.Dispose();

    private static readonly DateOnly Day = new(2026, 12, 10);

    private LedgerService Ledger(AppDbContext db) => new(db, new FixedCurrentUser("acc-1"), Options.Create(_store), _database.Clock, TestStoreSettings.Time(_database.Clock));

    private CashService Service(AppDbContext db) => new(db, Ledger(db), new FixedCurrentUser("acc-1"));

    private async Task<Dictionary<string, Guid>> ChartAsync(AppDbContext db)
    {
        await Ledger(db).EnsureDefaultChartAsync();
        return await db.LedgerAccounts.ToDictionaryAsync(a => a.Code, a => a.Id);
    }

    private static async Task<Dictionary<string, decimal>> BalancesAsync(LedgerService ledger) =>
        (await ledger.AccountsAsync()).ToDictionary(a => a.Code, a => a.Balance);

    [Fact]
    public async Task Each_kind_books_one_posted_entry_on_the_right_sides()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var cash = Service(db);

        // Owner pays capital into the bank, the bank pays rent and a supplier, the gateway settles to the bank less its fee.
        var capital = await cash.CreateAsync(new SaveCashRequest(CashKind.Receipt, Day, chart["1110"], chart["3100"], 1000, "Capital"));
        var rent = await cash.CreateAsync(new SaveCashRequest(CashKind.Expense, Day, chart["1110"], chart["5400"], 300, " Rent December ", Party: " Landlord ", Reference: "R-12"));
        await cash.CreateAsync(new SaveCashRequest(CashKind.Payment, Day, chart["1110"], chart["2100"], 200, "Supplier invoice 77", Party: "Supplier"));
        var gatewayIn = await Ledger(db).PostAutomaticAsync(new AutomaticEntry("test:gateway", Day, "Sales", [new(AccountRoles.Gateways, 500, 0), new(AccountRoles.Sales, 0, 500)]));
        Assert.True(gatewayIn.IsSuccess);
        var settlement = await cash.CreateAsync(new SaveCashRequest(CashKind.Transfer, Day, chart["1120"], chart["1110"], 500, "Settlement", Fee: 12.5m));

        Assert.True(capital.IsSuccess && rent.IsSuccess && settlement.IsSuccess);
        Assert.Equal(capital.Value.Number + 1, rent.Value.Number);
        var balances = await BalancesAsync(Ledger(db));
        Assert.Equal(1000 - 300 - 200 + 487.5m, balances["1110"]);
        Assert.Equal(0, balances["1120"]);
        Assert.Equal(300, balances["5400"]);
        Assert.Equal(12.5m, balances["5300"]);
        Assert.Equal(-200, balances["2100"]);
        Assert.Equal(1000, balances["3100"]);

        // The transaction points to its posted entry, staff's (not automatic), with party and reference as memo.
        var saved = await db.CashTransactions.AsNoTracking().SingleAsync(t => t.Id == rent.Value.Id);
        Assert.Equal(("Rent December", "Landlord", "R-12", rent.Value.EntryId, "acc-1"), (saved.Description, saved.Party, saved.Reference, saved.EntryId, saved.ActorUserId));
        var entry = (await Ledger(db).GetEntryAsync(rent.Value.EntryId))!;
        Assert.Equal((JournalEntryStatus.Posted, false, "Rent December", 300m), (entry.Status, entry.Automatic, entry.Description, entry.Total));
        Assert.All(entry.Lines, l => Assert.Equal("Landlord · R-12", l.Memo));
        Assert.Equal(CashRules.SourceType, await db.JournalEntries.Where(e => e.Id == rent.Value.EntryId).Select(e => e.SourceType).SingleAsync());
        Assert.Equal(4, await db.CashTransactions.CountAsync());
    }

    [Fact]
    public async Task Accounts_must_fit_the_kind_and_the_period_must_be_open()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var cash = Service(db);

        async Task<string?> Code(SaveCashRequest request) => (await cash.CreateAsync(request)).Error?.Code;

        // The money side is a cash, bank or gateway account.
        Assert.Equal(AccountingErrors.MoneyAccountInvalid, await Code(new(CashKind.Expense, Day, chart["1300"], chart["5400"], 10, "Odd")));
        Assert.Equal(AccountingErrors.MoneyAccountInvalid, await Code(new(CashKind.Expense, Day, chart["1"], chart["5400"], 10, "Header")));
        // An expense goes to an expense account; a transfer to a money account; a receipt or payment never to one.
        Assert.Equal(AccountingErrors.CounterAccountInvalid, await Code(new(CashKind.Expense, Day, chart["1100"], chart["2100"], 10, "Odd")));
        Assert.Equal(AccountingErrors.CounterAccountInvalid, await Code(new(CashKind.Transfer, Day, chart["1100"], chart["5400"], 10, "Odd")));
        Assert.Equal(AccountingErrors.CounterAccountInvalid, await Code(new(CashKind.Payment, Day, chart["1100"], chart["1110"], 10, "Odd")));
        Assert.Equal(AccountingErrors.CounterAccountInvalid, await Code(new(CashKind.Receipt, Day, chart["1100"], chart["1120"], 10, "Odd")));

        // An inactive account takes nothing.
        var ledger = Ledger(db);
        var petty = (await ledger.CreateAccountAsync(new SaveAccountRequest("1101", "Petty cash", AccountType.Asset, chart["1"], true, false, false, IsMoney: true))).Value;
        Assert.Equal(AccountingErrors.MoneyAccountInvalid, await Code(new(CashKind.Expense, Day, petty, chart["5400"], 10, "Odd")));

        await ledger.SaveSettingsAsync(new SaveAccountingSettingsRequest(Day));
        Assert.Equal(AccountingErrors.DateLocked, await Code(new(CashKind.Expense, Day, chart["1100"], chart["5400"], 10, "Closed")));
        Assert.True((await cash.CreateAsync(new(CashKind.Expense, Day.AddDays(1), chart["1100"], chart["5400"], 10, "Open"))).IsSuccess);
        // Refused attempts left nothing behind.
        Assert.Equal(1, await db.CashTransactions.CountAsync());
        Assert.Equal(1, await db.JournalEntries.CountAsync());
    }

    [Fact]
    public async Task Money_accounts_are_postable_assets_and_the_shops_own_stay_money_accounts()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var ledger = Ledger(db);

        var accounts = await ledger.AccountsAsync();
        Assert.Equal(["1100", "1110", "1120"], accounts.Where(a => a.IsMoney).Select(a => a.Code));
        var second = (await ledger.CreateAccountAsync(new SaveAccountRequest("1111", "Second bank", AccountType.Asset, chart["1"], true, true, false, IsMoney: true))).Value;
        Assert.True((await db.LedgerAccounts.AsNoTracking().SingleAsync(a => a.Id == second)).IsMoney);

        // Unticking the shop's bank keeps it a money account.
        await ledger.UpdateAccountAsync(chart["1110"], new SaveAccountRequest("1110", "Bank", AccountType.Asset, chart["1"], true, true, false));
        Assert.True((await db.LedgerAccounts.AsNoTracking().SingleAsync(a => a.Id == chart["1110"])).IsMoney);

        var validator = new SaveAccountRequestValidator();
        validator.TestValidate(new SaveAccountRequest("5900", "Odd", AccountType.Expense, null, true, true, false, IsMoney: true))
            .ShouldHaveValidationErrorFor(r => r.IsMoney).WithErrorCode(AccountingErrors.MoneyFlagInvalid);
        validator.TestValidate(new SaveAccountRequest("19", "Odd", AccountType.Asset, null, false, true, false, IsMoney: true))
            .ShouldHaveValidationErrorFor(r => r.IsMoney);
        validator.TestValidate(new SaveAccountRequest("1112", "Fine", AccountType.Asset, null, true, true, false, IsMoney: true))
            .ShouldNotHaveValidationErrorFor(r => r.IsMoney);
    }

    [Fact]
    public async Task The_list_filters_and_shows_voided_transactions()
    {
        await using var db = _database.CreateContext();
        var chart = await ChartAsync(db);
        var cash = Service(db);
        var rent = (await cash.CreateAsync(new(CashKind.Expense, Day, chart["1110"], chart["5400"], 300, "Rent", Party: "Landlord", Reference: "R-12"))).Value;
        var post = (await cash.CreateAsync(new(CashKind.Expense, Day.AddDays(1), chart["1100"], chart["5500"], 20, "Postage"))).Value;
        await cash.CreateAsync(new(CashKind.Receipt, Day.AddDays(2), chart["1110"], chart["3100"], 1000, "Capital"));

        var all = await cash.ListAsync(new CashListQuery(null, null, null, null, null));
        Assert.Equal(["Capital", "Postage", "Rent"], all.Items.Select(i => i.Description));
        var first = all.Items[2];
        Assert.Equal((CashKind.Expense, Day, "1110", "Bank", "5400", 300m, rent.Number, false),
            (first.Kind, first.Date, first.MoneyAccountCode, first.MoneyAccountName, first.CounterAccountCode, first.Amount, first.Number, first.Voided));

        Assert.Equal(2, (await cash.ListAsync(new CashListQuery(null, null, CashKind.Expense, null, null))).Total);
        Assert.Equal(["Postage"], (await cash.ListAsync(new CashListQuery(null, null, null, chart["1100"], null))).Items.Select(i => i.Description));
        Assert.Equal(["Capital", "Postage"], (await cash.ListAsync(new CashListQuery(Day.AddDays(1), Day.AddDays(2), null, null, null))).Items.Select(i => i.Description));
        Assert.Equal(["Rent"], (await cash.ListAsync(new CashListQuery(null, null, null, null, "landl"))).Items.Select(i => i.Description));
        Assert.Equal(["Rent"], (await cash.ListAsync(new CashListQuery(null, null, null, null, "r-12"))).Items.Select(i => i.Description));
        Assert.Equal(["Postage"], (await cash.ListAsync(new CashListQuery(null, null, null, null, post.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Items.Select(i => i.Description));

        // Reversing the entry voids the transaction.
        Assert.True((await Ledger(db).ReverseAsync(post.EntryId, new ReverseEntryRequest(null, "Wrong account"))).IsSuccess);
        Assert.True((await cash.ListAsync(new CashListQuery(null, null, CashKind.Expense, chart["1100"], null))).Items.Single().Voided);
        Assert.Equal(0, (await BalancesAsync(Ledger(db)))["5500"]);
    }

    [Fact]
    public void The_request_is_checked_before_anything_is_read()
    {
        var validator = new SaveCashRequestValidator();
        var money = Guid.NewGuid();
        var other = Guid.NewGuid();
        SaveCashRequest Request(decimal amount = 10, decimal fee = 0, CashKind kind = CashKind.Transfer, Guid? counter = null, string text = "Ok") =>
            new(kind, Day, money, counter ?? other, amount, text, fee);

        Assert.True(validator.Validate(Request(fee: 2)).IsValid);
        validator.TestValidate(Request(amount: 0)).ShouldHaveValidationErrorFor(r => r.Amount).WithErrorCode(AccountingErrors.AmountInvalid);
        validator.TestValidate(Request(amount: 1.005m)).ShouldHaveValidationErrorFor(r => r.Amount);
        validator.TestValidate(Request(fee: 10)).ShouldHaveValidationErrorFor(r => r.Fee).WithErrorCode(AccountingErrors.FeeInvalid);
        validator.TestValidate(Request(fee: -1)).ShouldHaveValidationErrorFor(r => r.Fee);
        validator.TestValidate(Request(fee: 1, kind: CashKind.Expense)).ShouldHaveValidationErrorFor(r => r.Fee);
        validator.TestValidate(Request(counter: money)).ShouldHaveValidationErrorFor(r => r.CounterAccountId).WithErrorCode(AccountingErrors.CounterAccountInvalid);
        validator.TestValidate(Request(text: " ")).ShouldHaveValidationErrorFor(r => r.Description).WithErrorCode(AccountingErrors.DescriptionRequired);
        validator.TestValidate(Request() with { Party = new string('p', 201) }).ShouldHaveValidationErrorFor(r => r.Party);
        validator.TestValidate(Request() with { Reference = new string('r', 101) }).ShouldHaveValidationErrorFor(r => r.Reference);
    }
}

public sealed class CashRulesTests
{
    private static readonly Guid Money = Guid.NewGuid();
    private static readonly Guid Counter = Guid.NewGuid();
    private static readonly Guid Fees = Guid.NewGuid();

    private static SaveCashRequest Request(CashKind kind, decimal amount, decimal fee = 0) => new(kind, new DateOnly(2026, 12, 1), Money, Counter, amount, "Text", fee);

    [Theory]
    [InlineData(CashKind.Expense)]
    [InlineData(CashKind.Payment)]
    public void Money_going_out_credits_the_money_account(CashKind kind)
    {
        var lines = CashRules.Lines(Request(kind, 40), null);
        Assert.Equal([(Counter, 40m, 0m), (Money, 0m, 40m)], lines.Select(l => (l.AccountId, l.Debit, l.Credit)));
    }

    [Fact]
    public void A_receipt_debits_the_money_account() =>
        Assert.Equal([(Money, 40m, 0m), (Counter, 0m, 40m)], CashRules.Lines(Request(CashKind.Receipt, 40), null).Select(l => (l.AccountId, l.Debit, l.Credit)));

    [Fact]
    public void A_transfer_books_what_arrived_and_the_fee()
    {
        Assert.Equal([(Counter, 97.5m, 0m), (Fees, 2.5m, 0m), (Money, 0m, 100m)],
            CashRules.Lines(Request(CashKind.Transfer, 100, 2.5m), Fees).Select(l => (l.AccountId, l.Debit, l.Credit)));
        Assert.Equal([(Counter, 100m, 0m), (Money, 0m, 100m)], CashRules.Lines(Request(CashKind.Transfer, 100), null).Select(l => (l.AccountId, l.Debit, l.Credit)));
        Assert.Throws<ArgumentNullException>(() => CashRules.Lines(Request(CashKind.Transfer, 100, 1), null));
    }

    [Theory]
    [InlineData(CashKind.Expense, AccountType.Expense, false, true)]
    [InlineData(CashKind.Expense, AccountType.Liability, false, false)]
    [InlineData(CashKind.Transfer, AccountType.Asset, true, true)]
    [InlineData(CashKind.Transfer, AccountType.Asset, false, false)]
    [InlineData(CashKind.Payment, AccountType.Liability, false, true)]
    [InlineData(CashKind.Payment, AccountType.Expense, false, true)]
    [InlineData(CashKind.Payment, AccountType.Asset, true, false)]
    [InlineData(CashKind.Receipt, AccountType.Equity, false, true)]
    [InlineData(CashKind.Receipt, AccountType.Asset, true, false)]
    public void The_other_side_fits_the_kind(CashKind kind, AccountType type, bool isMoney, bool allowed) =>
        Assert.Equal(allowed, CashRules.IsCounterAllowed(kind, type, isMoney));

    [Fact]
    public void The_memo_joins_party_and_reference()
    {
        Assert.Equal("Landlord · R-1", CashRules.Memo(" Landlord ", "R-1"));
        Assert.Equal("R-1", CashRules.Memo(" ", "R-1"));
        Assert.Null(CashRules.Memo(null, null));
        Assert.Equal(300, CashRules.Memo(new string('p', 200), new string('r', 100))!.Length);
    }

    [Theory]
    [InlineData(CashKind.Transfer, 10, 0, true)]
    [InlineData(CashKind.Transfer, 10, 9.99, true)]
    [InlineData(CashKind.Transfer, 10, 10, false)]
    [InlineData(CashKind.Receipt, 10, 1, false)]
    [InlineData(CashKind.Transfer, 10, 0.001, false)]
    public void Only_a_transfer_has_a_fee_below_its_amount(CashKind kind, double amount, double fee, bool valid) =>
        Assert.Equal(valid, CashRules.IsFeeValid(kind, (decimal)amount, (decimal)fee));
}
