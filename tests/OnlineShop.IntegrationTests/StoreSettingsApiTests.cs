using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Audit;
using OnlineShop.Application.Settings;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>Store settings on PostgreSQL: the admin's values reach the storefront and the sign-up rules at once.</summary>
public sealed class StoreSettingsApiTests(StoreSettingsApiTests.SettingsFactory factory) : IClassFixture<StoreSettingsApiTests.SettingsFactory>
{
    public sealed class SettingsFactory : ApiFactory
    {
        public const string Email = "settings-owner@shop.test";
        public const string Password = "settings pass 2026"; // test-only value for this throwaway database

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
    public async Task The_admins_settings_reach_the_storefront_and_sign_up()
    {
        using var anyone = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/settings")).StatusCode);

        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(SettingsFactory.Email, SettingsFactory.Password, false))).EnsureSuccessStatusCode();
        var before = await ReadAsync<StoreSettingsView>(await admin.GetAsync("/api/v1/admin/settings"));
        Assert.True(before.EmailSignUp is { On: true, Available: true });

        var invalid = await admin.PutAsJsonAsync("/api/v1/admin/settings",
            new SaveStoreSettingsRequest(null, null, null, null, "Mars/Olympus", true, true, true, true, null, null), Json);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var saved = await ReadAsync<StoreSettingsView>(await admin.PutAsJsonAsync("/api/v1/admin/settings",
            new SaveStoreSettingsRequest("Settings Shop", "hello@shop.test", "+374 10 123456", "Yerevan", "Asia/Yerevan", false, true, true, true, null, null), Json));
        Assert.Equal(("Settings Shop", "Asia/Yerevan"), (saved.Name, saved.TimeZone));

        using var store = JsonDocument.Parse(await anyone.GetStringAsync("/api/v1/store"));
        var root = store.RootElement;
        Assert.Equal("Settings Shop", root.GetProperty("name").GetString());
        Assert.Equal("hello@shop.test", root.GetProperty("contact").GetProperty("email").GetString());
        Assert.Equal("Asia/Yerevan", root.GetProperty("timeZone").GetString());
        Assert.False(root.GetProperty("signUp").GetProperty("email").GetBoolean());

        var register = await anyone.PostAsJsonAsync("/api/v1/account/register", new RegisterRequest("new-customer@shop.test", "a long pass 2026", "Ani", "en"));
        Assert.Equal(HttpStatusCode.BadRequest, register.StatusCode);
        Assert.Contains(AccountErrors.EmailSignUpDisabled, await register.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Trust seals only from their issuers' servers; the cookie banner switch reaches the storefront.
        var seal = new TrustBadgeView("eNamad", "https://trustseal.enamad.ir/?id=1&Code=a", "https://trustseal.enamad.ir/logo.aspx?id=1&Code=a");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/v1/admin/settings/badges",
            new SaveTrustBadgesRequest([seal with { ImageUrl = "https://example.com/seal.png" }]), Json)).StatusCode);
        Assert.Single(await ReadAsync<List<TrustBadgeView>>(await admin.PutAsJsonAsync("/api/v1/admin/settings/badges", new SaveTrustBadgesRequest([seal]), Json)));
        await ReadAsync<StoreSettingsView>(await admin.PutAsJsonAsync("/api/v1/admin/settings",
            new SaveStoreSettingsRequest("Settings Shop", "hello@shop.test", "+374 10 123456", "Yerevan", "Asia/Yerevan", false, true, true, true, null, null, CookieConsent: true), Json));
        using (var withSeal = JsonDocument.Parse(await anyone.GetStringAsync("/api/v1/store")))
        {
            Assert.True(withSeal.RootElement.GetProperty("cookieConsent").GetBoolean());
            Assert.Equal(seal.ImageUrl, withSeal.RootElement.GetProperty("trustBadges")[0].GetProperty("imageUrl").GetString());
        }

        // The change is in the audit log like every other staff change.
        var log = await ReadAsync<AuditPage>(await admin.GetAsync("/api/v1/admin/audit?entity=StoreSettings"));
        Assert.Contains(log.Items.SelectMany(i => i.Changes), c => c.Property == "Name" && c.After == "Settings Shop");

        // On again: customers can sign up with email.
        await ReadAsync<StoreSettingsView>(await admin.PutAsJsonAsync("/api/v1/admin/settings",
            new SaveStoreSettingsRequest(null, null, null, null, null, true, true, true, true, null, null), Json));
        Assert.Equal(HttpStatusCode.OK, (await anyone.PostAsJsonAsync("/api/v1/account/register",
            new RegisterRequest("new-customer@shop.test", "a long pass 2026", "Ani", "en"))).StatusCode);
    }
}
