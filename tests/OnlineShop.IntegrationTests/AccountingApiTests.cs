using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Accounts;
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
        Assert.Equal(1L, await ReadAsync<long>(await admin.PostAsync($"/api/v1/admin/accounting/entries/{unbalanced}/post", null)));
        // Posted: never changes again.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/admin/accounting/entries/{unbalanced}")).StatusCode);

        var trial = await ReadAsync<TrialBalance>(await admin.GetAsync("/api/v1/admin/accounting/trial-balance"));
        Assert.Equal((1000m, 1000m), (trial.TotalDebit, trial.TotalCredit));
        Assert.Equal(1000m, (await ReadAsync<List<AccountView>>(await admin.GetAsync("/api/v1/admin/accounting/accounts"))).Single(a => a.Id == bank.Id).Balance);

        Assert.Equal(2L, await ReadAsync<long>(await admin.PostAsJsonAsync($"/api/v1/admin/accounting/entries/{unbalanced}/reverse", new ReverseEntryRequest(null, "test"))));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/v1/admin/accounting/entries/{unbalanced}/reverse", new ReverseEntryRequest(null, null))).StatusCode);
        var journal = await ReadAsync<EntryPage>(await admin.GetAsync($"/api/v1/admin/accounting/entries?accountId={bank.Id}"));
        Assert.Equal(2, journal.Total);
        Assert.Equal(0m, (await ReadAsync<TrialBalance>(await admin.GetAsync("/api/v1/admin/accounting/trial-balance"))).TotalDebit);

        // Closing the books refuses earlier dates.
        await ReadAsync<AccountingSettingsView>(await admin.PutAsJsonAsync("/api/v1/admin/accounting/settings", new SaveAccountingSettingsRequest(day)));
        var late = await ReadAsync<Guid>(await admin.PostAsJsonAsync("/api/v1/admin/accounting/entries",
            new SaveEntryRequest(day, "Late", [new(bank.Id, 5, 0, null), new(capital.Id, 0, 5, null)])));
        var refused = await admin.PostAsync($"/api/v1/admin/accounting/entries/{late}/post", null);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(AccountingErrors.DateLocked, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
