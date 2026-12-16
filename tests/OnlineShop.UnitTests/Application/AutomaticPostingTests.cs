using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Common;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Payments;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Accounting;
using OnlineShop.Domain.Inventory;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Accounting;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class AutomaticPostingTests : DemoCatalogTestBase
{
    private SalesKit? _kit;

    private SalesKit Kit => _kit ??= new SalesKit(Database, Store);

    private const string Phone = "DEMO-PHN-001";

    private LedgerService Ledger(AppDbContext db) => new(db, new FixedCurrentUser(null), Options.Create(Store), Database.Clock, TestStoreSettings.Time(Database.Clock));

    private AutomaticPostingService Posting(AppDbContext db) =>
        new(db, Ledger(db), Options.Create(Store), Database.Clock, TestStoreSettings.Time(Database.Clock), NullLogger<AutomaticPostingService>.Instance);

    /// <summary>The books start now; the phone gets a known cost from a purchase.</summary>
    private async Task<Guid> StartAsync()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        Database.Clock.Advance(TimeSpan.FromMinutes(1));
        await Ledger(db).EnsureDefaultChartAsync();
        Database.Clock.Advance(TimeSpan.FromMinutes(1));
        var phone = await db.Products.Where(p => p.SKU == Phone).Select(p => p.Id).SingleAsync();
        var ledger = TestLedger.For(db, Store);
        await ledger.PostAsync(await ledger.DefaultWarehouseIdAsync(), new StockItem(phone, null), StockMovementKind.Receipt, 10, "PR-1", unitCost: 80);
        return phone;
    }

    /// <summary>A guest's order of one phone, paid through the fake gateway (or left unpaid at the items' loss).</summary>
    private async Task<(long Number, Guid Payment)> PaidOrderAsync(bool takeTheStock = false)
    {
        var number = await NumberOfAsync(Phone);
        await using var db = Database.CreateContext();
        var owner = new CartOwner(null, CartService.NewGuestToken());
        await new CartService(db, Options.Create(Store)).AddAsync(owner, new AddToCartRequest(number, null, 1), "en");
        var method = await db.ShippingMethods.Select(m => (Guid?)m.Id).FirstOrDefaultAsync()
            ?? (await new ShippingMethodService(db, Options.Create(Store)).CreateAsync(
                new SaveShippingMethodRequest([new LocalizedText("fa", "پست", null, null)], false, 5, 0, null, [], null, null, true, 0))).Value.Id;
        var checkout = Kit.Checkout(db);
        var total = (await checkout.QuoteAsync(owner, new CheckoutQuoteRequest("IR", method, null), "en")).Totals.Total;
        var placed = (await checkout.PlaceAsync(owner, new PlaceOrderRequest(method, null,
            new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false), false, "sara@example.com", null, null, null, null, total), "en")).Value;
        var orderId = await db.Orders.Where(o => o.Number == placed.Number).Select(o => o.Id).SingleAsync();
        await Kit.Payments(db).StartAsync(orderId, new StartPaymentRequest("fake", "en"));
        if (takeTheStock)
        {
            await Kit.Reservations(db).ReleaseAsync(OrderLifecycleService.ReservationReference(placed.Number));
            var product = await db.Products.AsNoTracking().Where(p => p.SKU == Phone).Select(p => p.Id).SingleAsync();
            await TestLedger.For(db, Store).SetTotalAsync(new StockItem(product, null), 0, "test");
        }
        var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.OrderId == orderId);
        await Kit.Payments(db).CompleteAsync(payment.Id, new Dictionary<string, string>());
        return (placed.Number, payment.Id);
    }

    private async Task<List<(string Code, decimal Debit, decimal Credit, string? Currency)>> LinesAsync(string sourceKey)
    {
        await using var db = Database.CreateContext();
        var entry = await db.JournalEntries.AsNoTracking().SingleAsync(e => e.SourceKey == sourceKey);
        return (await db.JournalLines.AsNoTracking().Where(l => l.EntryId == entry.Id).OrderBy(l => l.LineNumber)
                .Join(db.LedgerAccounts, l => l.AccountId, a => a.Id, (l, a) => new { a.Code, l.Debit, l.Credit, l.Currency }).ToListAsync())
            .Select(l => (l.Code, l.Debit, l.Credit, l.Currency)).ToList();
    }

    [Fact]
    public async Task Sales_refunds_and_stock_are_booked_once_from_the_day_the_books_start()
    {
        var phone = await StartAsync();
        var (number, payment) = await PaidOrderAsync();
        await using var db = Database.CreateContext();
        var posting = Posting(db);

        // The purchase and the sale (the demo stock from before the books has no cost: no opening inventory).
        Assert.Equal(2, await posting.PostPendingAsync());
        Assert.Equal(0, await posting.PostPendingAsync());
        Assert.True(await db.AccountingSettings.Select(s => s.OpeningBooked).SingleAsync());

        var order = await db.Orders.AsNoTracking().SingleAsync(o => o.Number == number);
        var sold = await db.StockMovements.AsNoTracking().SingleAsync(m => m.Reference == $"order:{number}" && m.Kind == StockMovementKind.Sale);
        var sale = await LinesAsync($"order:{number}:paid");
        Assert.Equal(("1120", order.Total), (sale[0].Code, sale[0].Debit));
        Assert.Equal(("4100", order.Subtotal), (sale.Single(l => l.Code == "4100").Code, sale.Single(l => l.Code == "4100").Credit));
        Assert.Equal(order.Shipping, sale.Single(l => l.Code == "4200").Credit);
        Assert.Equal(-sold.Quantity * sold.UnitCost!.Value, sale.Single(l => l.Code == "5100").Debit);
        Assert.Equal(sale.Single(l => l.Code == "5100").Debit, sale.Single(l => l.Code == "1300").Credit);
        // The purchase is owed to the supplier.
        Assert.Equal([("1300", 800m, 0m, (string?)null), ("2100", 0m, 800m, null)], await LinesAsync((await db.JournalEntries.SingleAsync(e => e.SourceType == EntrySources.Stock)).SourceKey!));

        // A refund through the gateway, a goods issue: booked on the next run.
        Kit.StaffUserId = "staff-1";
        await Kit.Returns(db).RefundAsync(number, new RecordRefundRequest(10, null, null, null, payment));
        var ledger = TestLedger.For(db, Store);
        await ledger.PostAsync(await ledger.DefaultWarehouseIdAsync(), new StockItem(phone, null), StockMovementKind.Issue, -1, "damaged");
        Database.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, await posting.PostPendingAsync());
        var refund = await db.Refunds.AsNoTracking().SingleAsync();
        Assert.Equal([("4400", 10m, 0m, (string?)null), ("1120", 0m, 10m, null)], await LinesAsync($"refund:{refund.Id:N}"));
        var issue = await db.JournalEntries.AsNoTracking().Where(e => e.SourceType == EntrySources.Stock).OrderByDescending(e => e.Number).FirstAsync();
        Assert.Equal(["5200", "1300"], (await LinesAsync(issue.SourceKey!)).Select(l => l.Code));

        // Everything balances.
        var trial = await Ledger(db).TrialBalanceAsync(DateOnly.FromDateTime(Database.Clock.GetUtcNow().UtcDateTime));
        Assert.Equal(trial.TotalDebit, trial.TotalCredit);
        Assert.True(trial.TotalDebit > 0);
    }

    [Fact]
    public async Task Money_for_an_order_that_could_not_take_it_is_a_deposit_until_paid_back()
    {
        await StartAsync();
        var (number, payment) = await PaidOrderAsync(takeTheStock: true);
        await using var db = Database.CreateContext();
        var posting = Posting(db);
        await posting.PostPendingAsync();
        // Not right away: the payment may still be on its way to becoming a sale.
        Assert.False(await db.JournalEntries.AnyAsync(e => e.SourceType == EntrySources.Deposit));

        Database.Clock.Advance(AutomaticPostingService.DepositDelay + TimeSpan.FromMinutes(1));
        Assert.Equal(1, await posting.PostPendingAsync());
        var paid = await db.Payments.AsNoTracking().SingleAsync(p => p.Id == payment);
        Assert.Equal([("1120", paid.Amount, 0m, (string?)null), ("2300", 0m, paid.Amount, null)], await LinesAsync($"payment:{payment:N}:deposit"));

        Kit.StaffUserId = "staff-1";
        await Kit.Returns(db).RefundAsync(number, new RecordRefundRequest(paid.Amount, null, null, null, payment));
        Assert.Equal(1, await posting.PostPendingAsync());
        var refund = await db.Refunds.AsNoTracking().SingleAsync();
        Assert.Equal(["2300", "1120"], (await LinesAsync($"refund:{refund.Id:N}")).Select(l => l.Code));
    }

    [Fact]
    public async Task The_worker_books_until_nothing_is_left_and_never_throws()
    {
        await StartAsync();
        await PaidOrderAsync();
        var services = new ServiceCollection();
        services.AddScoped(_ => Database.CreateContext());
        services.AddScoped(sp => Posting(sp.GetRequiredService<AppDbContext>()));
        await using var provider = services.BuildServiceProvider();
        var worker = new AccountingWorker(provider.GetRequiredService<IServiceScopeFactory>(), Database.Clock, NullLogger<AccountingWorker>.Instance);

        Assert.Equal(2, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        await using var empty = new ServiceCollection().BuildServiceProvider();
        Assert.Equal(0, await new AccountingWorker(empty.GetRequiredService<IServiceScopeFactory>(), Database.Clock, NullLogger<AccountingWorker>.Instance).RunOnceAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Stock_held_before_the_books_start_is_the_opening_inventory()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var phone = await db.Products.Where(p => p.SKU == Phone).Select(p => p.Id).SingleAsync();
        var ledger = TestLedger.For(db, Store);
        await ledger.PostAsync(await ledger.DefaultWarehouseIdAsync(), new StockItem(phone, null), StockMovementKind.Receipt, 4, "PR-9", unitCost: 25.5m);
        Database.Clock.Advance(TimeSpan.FromMinutes(1));
        await Ledger(db).EnsureDefaultChartAsync();

        Assert.Equal(1, await Posting(db).PostPendingAsync());
        Assert.Equal([("1300", 102m, 0m, (string?)null), ("3300", 0m, 102m, null)], await LinesAsync("opening:inventory"));
        // The purchase itself was before the books: not booked again.
        Assert.False(await db.JournalEntries.AnyAsync(e => e.SourceType == EntrySources.Stock));
        Assert.Equal(0, await Posting(db).PostPendingAsync());
    }

    [Fact]
    public async Task Nothing_is_booked_before_the_chart_exists()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        Assert.Equal(0, await Posting(db).PostPendingAsync());
    }
}

public sealed class PostingRulesTests
{
    private static SaleSource Sale(decimal subtotal = 100, decimal discount = 10, decimal shipping = 10, decimal tax = 10, decimal rate = 1, bool included = true, string currency = "EUR") =>
        new(7, DateTime.UtcNow, Guid.NewGuid(), 1001, currency, rate, subtotal, discount, shipping, tax, 10, included, included ? subtotal - discount + shipping : subtotal - discount + shipping + tax);

    private static decimal Of(IReadOnlyList<AutomaticLine> lines, string role, bool debit) => lines.Where(l => l.Role == role).Sum(l => debit ? l.Debit : l.Credit);

    [Fact]
    public void A_sale_with_tax_inside_splits_it_from_goods_and_shipping()
    {
        // Total 100 − 10 + 10 = 100 with 10 % inside: shipping tax 0.91, goods tax 9.09.
        var lines = AutomaticPostingService.SaleLines(Sale(tax: 9.09m + 0.91m), 40, online: false, "EUR");
        Assert.Equal(100m, Of(lines, AccountRoles.Bank, true));
        Assert.Equal(90.91m, Of(lines, AccountRoles.Sales, false));
        Assert.Equal(9.09m, Of(lines, AccountRoles.ShippingIncome, false));
        Assert.Equal((10m, 10m), (Of(lines, AccountRoles.TaxPayable, false), Of(lines, AccountRoles.SalesDiscounts, true)));
        Assert.Equal((40m, 40m), (Of(lines, AccountRoles.CostOfGoodsSold, true), Of(lines, AccountRoles.Inventory, false)));
        Assert.True(Ledger.IsBalanced(lines.Select(l => (l.Debit, l.Credit))));
    }

    [Fact]
    public void A_sale_with_tax_added_and_in_another_currency_is_booked_in_the_base_currency()
    {
        // In USD at 1.08 per EUR; the money line keeps the dollars and takes up the rounding.
        var lines = AutomaticPostingService.SaleLines(Sale(subtotal: 108, discount: 0, shipping: 5.4m, tax: 11.34m, rate: 1.08m, included: false, currency: "USD"), 0, online: true, "EUR");
        var money = lines.Single(l => l.Role == AccountRoles.Gateways);
        Assert.Equal((115.5m, "USD", 124.74m, 1.08m), (money.Debit, money.Currency, money.CurrencyAmount, money.ExchangeRate));
        Assert.Equal((100m, 5m, 10.5m), (Of(lines, AccountRoles.Sales, false), Of(lines, AccountRoles.ShippingIncome, false), Of(lines, AccountRoles.TaxPayable, false)));
        Assert.True(Ledger.IsBalanced(lines.Where(l => l.Debit != 0 || l.Credit != 0).Select(l => (l.Debit, l.Credit))));
        Assert.Equal(92.59m, AutomaticPostingService.ToBase(100, 1.08m));
        Assert.Equal(100m, AutomaticPostingService.ToBase(100, 1));
    }

    [Theory]
    [InlineData(StockMovementKind.Receipt, 5, "PR-3", AccountRoles.Inventory, AccountRoles.Payable)]
    [InlineData(StockMovementKind.Receipt, 5, "found", AccountRoles.Inventory, AccountRoles.InventoryDifferences)]
    [InlineData(StockMovementKind.Issue, -5, null, AccountRoles.InventoryDifferences, AccountRoles.Inventory)]
    [InlineData(StockMovementKind.Return, 5, "R-1", AccountRoles.Inventory, AccountRoles.CostOfGoodsSold)]
    [InlineData(StockMovementKind.Adjustment, 5, "ST-1", AccountRoles.Inventory, AccountRoles.InventoryDifferences)]
    [InlineData(StockMovementKind.Adjustment, -5, "ST-1", AccountRoles.InventoryDifferences, AccountRoles.Inventory)]
    public void Stock_movements_are_valued_at_their_unit_cost(StockMovementKind kind, int quantity, string? reference, string debit, string credit)
    {
        var lines = AutomaticPostingService.StockLines(new StockMovement { Kind = kind, Quantity = quantity, Reference = reference, UnitCost = 12.345m });
        Assert.Equal([(debit, 61.73m, 0m), (credit, 0m, 61.73m)], lines.Select(l => (l.Role, l.Debit, l.Credit)));
    }

    [Fact]
    public void A_movement_worth_nothing_books_nothing() =>
        Assert.Empty(AutomaticPostingService.StockLines(new StockMovement { Kind = StockMovementKind.Issue, Quantity = -2, UnitCost = 0 }));
}
