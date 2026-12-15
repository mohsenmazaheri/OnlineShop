using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnlineShop.Application.Accounting;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Accounting;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>The books on PostgreSQL: the seeded chart, a draft posted with the next number, its reversal and the trial balance.</summary>
public sealed class AccountingApiTests(AccountingApiTests.BooksFactory factory) : IClassFixture<AccountingApiTests.BooksFactory>
{
    public sealed class BooksFactory : ApiFactory
    {
        public const string Email = "books-owner@shop.test";
        public const string Password = "books pass 2026"; // test-only value for this throwaway database

        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Database:AdminEmail"] = Email,
            ["Database:AdminPassword"] = Password,
        };
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    [Fact]
    public async Task Staff_post_a_balanced_entry_reverse_it_and_the_trial_balance_follows()
    {
        using var anyone = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/accounting/accounts")).StatusCode);

        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(BooksFactory.Email, BooksFactory.Password, false))).EnsureSuccessStatusCode();
        // The test shop's default language is Persian: so are the seeded account names.
        var accounts = await ReadAsync<List<AccountView>>(await admin.GetAsync("/api/v1/admin/accounting/accounts"));
        var bank = accounts.Single(a => a.SystemRole == AccountRoles.Bank);
        var capital = accounts.Single(a => a.SystemRole == AccountRoles.Capital);
        Assert.Equal(("1110", "بانک"), (bank.Code, bank.Name));

        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var unbalanced = await ReadAsync<Guid>(await admin.PostAsJsonAsync("/api/v1/admin/accounting/entries",
            new SaveEntryRequest(day, "Capital", [new(bank.Id, 1000, 0, null), new(capital.Id, 0, 900, null)])));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/v1/admin/accounting/entries/{unbalanced}/post", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/v1/admin/accounting/entries/{unbalanced}",
            new SaveEntryRequest(day, "Capital", [new(bank.Id, 1000, 0, null), new(capital.Id, 0, 1000, "owner")]))).StatusCode);
        // The other test of this class may have booked first: compare with what was there.
        var before = await ReadAsync<TrialBalance>(await admin.GetAsync("/api/v1/admin/accounting/trial-balance"));
        var bankBefore = (await ReadAsync<List<AccountView>>(await admin.GetAsync("/api/v1/admin/accounting/accounts"))).Single(a => a.Id == bank.Id).Balance;
        var number = await ReadAsync<long>(await admin.PostAsync($"/api/v1/admin/accounting/entries/{unbalanced}/post", null));
        Assert.True(number >= 1);
        // Posted: never changes again.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/admin/accounting/entries/{unbalanced}")).StatusCode);

        var trial = await ReadAsync<TrialBalance>(await admin.GetAsync("/api/v1/admin/accounting/trial-balance"));
        Assert.Equal(trial.TotalDebit, trial.TotalCredit);
        Assert.Equal(bankBefore + 1000m, (await ReadAsync<List<AccountView>>(await admin.GetAsync("/api/v1/admin/accounting/accounts"))).Single(a => a.Id == bank.Id).Balance);

        Assert.Equal(number + 1, await ReadAsync<long>(await admin.PostAsJsonAsync($"/api/v1/admin/accounting/entries/{unbalanced}/reverse", new ReverseEntryRequest(null, "test"))));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/v1/admin/accounting/entries/{unbalanced}/reverse", new ReverseEntryRequest(null, null))).StatusCode);
        var journal = await ReadAsync<EntryPage>(await admin.GetAsync($"/api/v1/admin/accounting/entries?accountId={bank.Id}"));
        Assert.Contains(journal.Items, e => e.Number == number && e.Reversed);
        Assert.Contains(journal.Items, e => e.Number == number + 1 && e.IsReversal && e.Description == $"Reversal of #{number}: test");
        Assert.Equal(before.TotalDebit, (await ReadAsync<TrialBalance>(await admin.GetAsync("/api/v1/admin/accounting/trial-balance"))).TotalDebit);

        // Closing the books refuses earlier dates.
        await ReadAsync<AccountingSettingsView>(await admin.PutAsJsonAsync("/api/v1/admin/accounting/settings", new SaveAccountingSettingsRequest(day)));
        var late = await ReadAsync<Guid>(await admin.PostAsJsonAsync("/api/v1/admin/accounting/entries",
            new SaveEntryRequest(day, "Late", [new(bank.Id, 5, 0, null), new(capital.Id, 0, 5, null)])));
        var refused = await admin.PostAsync($"/api/v1/admin/accounting/entries/{late}/post", null);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(AccountingErrors.DateLocked, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_paid_order_and_its_purchase_are_booked_automatically()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(BooksFactory.Email, BooksFactory.Password, false))).EnsureSuccessStatusCode();
        var word = Guid.NewGuid().ToString("N")[..6];
        var category = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync("/api/v1/admin/catalog/categories", new SaveCatalogNodeRequest([new("fa", $"دفتر {word}", null, null)])));
        var sub = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/categories/{category.Id}/subcategories", new SaveCatalogNodeRequest([new("fa", "زیر", null, null)])));
        var group = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/subcategories/{sub.Id}/groups", new SaveCatalogNodeRequest([new("fa", "گروه", null, null)])));
        var product = await ReadAsync<ProductEditView>(await admin.PostAsJsonAsync("/api/v1/admin/products", new SaveProductRequest(
            $"ACC-{word}", 100, null, 0, true, group.Id, [new("fa", $"کیف {word}", null, null)], [])));
        var post = await ReadAsync<ShippingMethodAdminView>(await admin.PostAsJsonAsync("/api/v1/admin/shipping",
            new SaveShippingMethodRequest([new("fa", "پست", null, null)], false, 10, 0, null, [], null, null, true, 0)));

        // Stock bought at a known cost (a receipt with cost, as a purchase books it).
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OnlineShop.Infrastructure.Persistence.AppDbContext>();
            var productId = db.Products.Where(p => p.PublicNumber == product.Number).Select(p => p.Id).Single();
            var ledger = scope.ServiceProvider.GetRequiredService<OnlineShop.Application.Inventory.StockLedger>();
            await ledger.PostAsync(await ledger.DefaultWarehouseIdAsync(), new OnlineShop.Application.Inventory.StockItem(productId, null),
                OnlineShop.Domain.Inventory.StockMovementKind.Receipt, 3, "PR-77", unitCost: 40);
        }

        using var guest = factory.CreateClient();
        (await guest.PostAsJsonAsync("/api/v1/cart/items", new AddToCartRequest(product.Number, null, 2))).EnsureSuccessStatusCode();
        var placed = await ReadAsync<PlacedOrderView>(await guest.PostAsJsonAsync("/api/v1/checkout/orders?locale=fa", new PlaceOrderRequest(
            post.Id, null, new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false), false,
            $"books-{word}@example.com", null, null, null, null, 210)));
        (await admin.PostAsJsonAsync($"/api/v1/admin/orders/{placed.Number}/paid", new OrderActionRequest("card to card"))).EnsureSuccessStatusCode();

        using (var scope = factory.Services.CreateScope())
            Assert.True(await scope.ServiceProvider.GetRequiredService<AutomaticPostingService>().PostPendingAsync() >= 2);

        var journal = await ReadAsync<EntryPage>(await admin.GetAsync($"/api/v1/admin/accounting/entries?q=order:{placed.Number}"));
        var sale = await ReadAsync<EntryView>(await admin.GetAsync($"/api/v1/admin/accounting/entries/{Assert.Single(journal.Items).Id}"));
        // Paid by hand: into the bank; 200 of goods and 10 of shipping; two units at 40 out of stock.
        Assert.Equal((210m, "1110"), (sale.Lines.Single(l => l.Debit > 0 && l.AccountCode == "1110").Debit, "1110"));
        Assert.Equal(200m, sale.Lines.Single(l => l.AccountCode == "4100").Credit);
        Assert.Equal((80m, 80m), (sale.Lines.Single(l => l.AccountCode == "5100").Debit, sale.Lines.Single(l => l.AccountCode == "1300").Credit));
        var purchase = await ReadAsync<EntryPage>(await admin.GetAsync("/api/v1/admin/accounting/entries?q=PR-77"));
        Assert.Equal(120m, Assert.Single(purchase.Items).Total);
    }

    [Fact]
    public async Task Cash_transactions_are_booked_at_once_listed_and_voided_by_reversal()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(BooksFactory.Email, BooksFactory.Password, false))).EnsureSuccessStatusCode();
        var accounts = await ReadAsync<List<AccountView>>(await admin.GetAsync("/api/v1/admin/accounting/accounts"));
        var bank = accounts.Single(a => a.SystemRole == AccountRoles.Bank);
        var gateways = accounts.Single(a => a.SystemRole == AccountRoles.Gateways);
        var expenses = accounts.Single(a => a.SystemRole == AccountRoles.GeneralExpenses);
        Assert.True(bank.IsMoney && gateways.IsMoney && !expenses.IsMoney);
        // The other tests may close the books up to today.
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);

        var refused = await admin.PostAsJsonAsync("/api/v1/admin/accounting/cash", new SaveCashRequest(CashKind.Expense, day, expenses.Id, bank.Id, 10, "Odd"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(AccountingErrors.MoneyAccountInvalid, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var invalid = await admin.PostAsJsonAsync("/api/v1/admin/accounting/cash", new SaveCashRequest(CashKind.Expense, day, bank.Id, expenses.Id, 10, "Odd", Fee: 1));
        Assert.Contains(AccountingErrors.FeeInvalid, await invalid.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var rent = await ReadAsync<CashBooked>(await admin.PostAsJsonAsync("/api/v1/admin/accounting/cash",
            new SaveCashRequest(CashKind.Expense, day, bank.Id, expenses.Id, 250, "Rent", Party: "Landlord", Reference: "INV-CASH-1")));
        var settled = await ReadAsync<CashBooked>(await admin.PostAsJsonAsync("/api/v1/admin/accounting/cash",
            new SaveCashRequest(CashKind.Transfer, day, gateways.Id, bank.Id, 100, "Gateway settlement", Fee: 3)));
        Assert.True(settled.Number > rent.Number);

        var entry = await ReadAsync<EntryView>(await admin.GetAsync($"/api/v1/admin/accounting/entries/{settled.EntryId}"));
        Assert.Equal([("1110", 97m, 0m), ("5300", 3m, 0m), ("1120", 0m, 100m)], entry.Lines.Select(l => (l.AccountCode, l.Debit, l.Credit)));
        Assert.Equal(JournalEntryStatus.Posted, entry.Status);

        var list = await ReadAsync<CashPage>(await admin.GetAsync("/api/v1/admin/accounting/cash?kind=Expense&q=inv-cash"));
        var row = Assert.Single(list.Items);
        Assert.Equal((rent.Id, "Landlord", 250m, false), (row.Id, row.Party, row.Amount, row.Voided));

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/v1/admin/accounting/entries/{rent.EntryId}/reverse", new ReverseEntryRequest(day, "Wrong"))).StatusCode);
        Assert.True(Assert.Single((await ReadAsync<CashPage>(await admin.GetAsync("/api/v1/admin/accounting/cash?q=INV-CASH-1"))).Items).Voided);
    }

    [Fact]
    public async Task Reports_read_the_books_and_download_as_excel()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(BooksFactory.Email, BooksFactory.Password, false))).EnsureSuccessStatusCode();
        var accounts = await ReadAsync<List<AccountView>>(await admin.GetAsync("/api/v1/admin/accounting/accounts"));
        var bank = accounts.Single(a => a.SystemRole == AccountRoles.Bank);
        var expenses = accounts.Single(a => a.SystemRole == AccountRoles.GeneralExpenses);
        // Far in the future, so the other tests of this class (and their closed period) do not touch it.
        var day = new DateOnly(2031, 3, 10);
        await ReadAsync<CashBooked>(await admin.PostAsJsonAsync("/api/v1/admin/accounting/cash",
            new SaveCashRequest(CashKind.Expense, day, bank.Id, expenses.Id, 40, "Report rent")));
        var period = "from=2031-03-01&to=2031-03-31";

        var pl = await ReadAsync<ProfitAndLoss>(await admin.GetAsync($"/api/v1/admin/accounting/reports/profit-loss?{period}"));
        Assert.Equal((40m, -40m), (pl.TotalExpenses, pl.NetProfit));
        var sheet = await ReadAsync<BalanceSheet>(await admin.GetAsync("/api/v1/admin/accounting/reports/balance-sheet?asOf=2031-03-31"));
        Assert.True(sheet.Balanced);
        var ledger = await ReadAsync<AccountLedger>(await admin.GetAsync($"/api/v1/admin/accounting/reports/ledger?accountId={bank.Id}&{period}"));
        Assert.Equal(ledger.Opening - 40, ledger.Closing);
        Assert.Equal("Report rent", Assert.Single(ledger.Lines).Description);
        var sales = await ReadAsync<SalesReport>(await admin.GetAsync($"/api/v1/admin/accounting/reports/sales?{period}&groupBy=Day&locale=fa"));
        Assert.Empty(sales.Rows);
        await ReadAsync<TaxReport>(await admin.GetAsync($"/api/v1/admin/accounting/reports/tax?{period}"));
        await ReadAsync<InventoryValueReport>(await admin.GetAsync("/api/v1/admin/accounting/reports/inventory?locale=en"));

        var backwards = await admin.GetAsync("/api/v1/admin/accounting/reports/profit-loss?from=2031-03-31&to=2031-03-01");
        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
        Assert.Contains(AccountingErrors.PeriodInvalid, await backwards.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var excel = await admin.GetAsync($"/api/v1/admin/accounting/reports/ledger/xlsx?accountId={bank.Id}&{period}&locale=fa");
        Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", excel.Content.Headers.ContentType?.MediaType);
        Assert.Equal("ledger.xlsx", excel.Content.Headers.ContentDisposition?.FileNameStar ?? excel.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/admin/accounting/reports/odd/xlsx")).StatusCode);

        using var anyone = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/accounting/reports/balance-sheet")).StatusCode);
    }
}
