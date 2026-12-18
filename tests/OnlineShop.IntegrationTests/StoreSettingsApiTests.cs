using Microsoft.Extensions.DependencyInjection;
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

    private static readonly string[] GoogleOff = ["google"];
    private static readonly string[] UnknownOff = ["bing"];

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
        Assert.Equal(HttpStatusCode.Accepted, (await anyone.PostAsJsonAsync("/api/v1/account/register",
            new RegisterRequest("new-customer@shop.test", "a long pass 2026", "Ani", "en"))).StatusCode);
    }

    [Fact]
    public async Task Marketing_tags_reach_the_storefront_and_page_views_are_counted()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(SettingsFactory.Email, SettingsFactory.Password, false))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/v1/admin/settings/tags", new MarketingTags("GTM-<x>", null, null, null, null), Json)).StatusCode);
        var tags = await ReadAsync<MarketingTags>(await admin.PutAsJsonAsync("/api/v1/admin/settings/tags", new MarketingTags("gtm-ab12cd", null, null, null, null), Json));
        Assert.Equal("GTM-AB12CD", tags.GtmId);

        using var anyone = factory.CreateClient();
        using (var store = JsonDocument.Parse(await anyone.GetStringAsync("/api/v1/store")))
            Assert.Equal("GTM-AB12CD", store.RootElement.GetProperty("tags").GetProperty("gtmId").GetString());

        // Page views from a browser (twice, the same page: one counter row, PostgreSQL's ON CONFLICT); a bot is left out.
        async Task ViewAsync(string userAgent, string path, string? referrer, bool landing)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/analytics/views") { Content = JsonContent.Create(new { path, referrer, landing }) };
            request.Headers.UserAgent.ParseAdd(userAgent);
            Assert.Equal(HttpStatusCode.NoContent, (await anyone.SendAsync(request)).StatusCode);
        }
        await ViewAsync("Mozilla/5.0 Firefox/140.0", "/fa/c/lamps", "https://www.google.com/", landing: true);
        await ViewAsync("Mozilla/5.0 Firefox/140.0", "/fa/c/lamps", null, landing: false);
        await ViewAsync("Googlebot/2.1", "/fa/c/lamps", null, landing: true);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/analytics")).StatusCode);
        using var report = JsonDocument.Parse(await (await admin.GetAsync("/api/v1/admin/analytics")).Content.ReadAsStringAsync());
        var lamps = report.RootElement.GetProperty("pages").EnumerateArray().Single(p => p.GetProperty("target").GetString() == "c/lamps");
        Assert.Equal((2, 1), (lamps.GetProperty("views").GetInt64(), lamps.GetProperty("visits").GetInt64()));
        Assert.Contains(report.RootElement.GetProperty("referrers").EnumerateArray(), r => r.GetProperty("target").GetString() == "google.com");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/v1/admin/analytics?from=2026-02-01&to=2026-01-01")).StatusCode);
    }

    [Fact]
    public async Task Not_found_addresses_channels_and_search_phrases_are_reported()
    {
        using var anyone = factory.CreateClient();
        async Task NotFoundAsync(string path, string? referrer)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/analytics/not-found") { Content = JsonContent.Create(new { path, referrer }) };
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 Firefox/140.0");
            Assert.Equal(HttpStatusCode.NoContent, (await anyone.SendAsync(request)).StatusCode);
        }
        // The first hit inserts (PostgreSQL's INSERT … SELECT … ON CONFLICT), the next ones add up.
        await NotFoundAsync("/fa/p/99999/old", "https://www.bing.com/");
        await NotFoundAsync("/fa/p/99999/old/?x=1", null);
        await NotFoundAsync("/api/v1/nothing", null);

        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(SettingsFactory.Email, SettingsFactory.Password, false))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/analytics/not-found")).StatusCode);
        using (var missing = JsonDocument.Parse(await admin.GetStringAsync("/api/v1/admin/analytics/not-found")))
        {
            var row = Assert.Single(missing.RootElement.EnumerateArray());
            Assert.Equal(("/fa/p/99999/old", 2L, false), (row.GetProperty("path").GetString(), row.GetProperty("hits").GetInt64(), row.GetProperty("hasRedirect").GetBoolean()));
        }
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/v1/admin/analytics/not-found?path=%2Ffa%2Fp%2F99999%2Fold")).StatusCode);
        Assert.Empty(JsonElement.Parse(await admin.GetStringAsync("/api/v1/admin/analytics/not-found")).EnumerateArray());

        using (var channels = JsonDocument.Parse(await admin.GetStringAsync("/api/v1/admin/analytics/channels?firstTouch=true")))
            Assert.True(channels.RootElement.GetProperty("firstTouch").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/v1/admin/analytics/channels?from=2026-02-01&to=2026-01-01")).StatusCode);
        using (var search = JsonDocument.Parse(await admin.GetStringAsync("/api/v1/admin/analytics/search?locale=fa")))
            Assert.True(search.RootElement.TryGetProperty("notFound", out _));
    }

    [Fact]
    public async Task Product_feeds_are_served_to_services_and_switched_by_the_admin()
    {
        using (var scope = factory.Services.CreateScope())
        {
            // A published product with an offer, written straight to PostgreSQL (the catalogue has its own tests).
            var db = scope.ServiceProvider.GetRequiredService<OnlineShop.Infrastructure.Persistence.AppDbContext>();
            var category = new OnlineShop.Domain.Catalog.Category { Name = "کالای دیجیتال", Slug = $"digital-{Guid.NewGuid():N}" };
            var sub = new OnlineShop.Domain.Catalog.SubCategory { Name = "گوشی", Slug = "phones", Category = category };
            var group = new OnlineShop.Domain.Catalog.ProductGroup { Name = "گوشی هوشمند", SubCategory = sub };
            db.Products.Add(new OnlineShop.Domain.Catalog.Product
            {
                Name = "گوشی آزمایشی", Slug = "test-phone", SKU = "FEED-1", PublicNumber = 777_001, Price = 25_890_000, CompareAtPrice = 29_990_000,
                IsPublished = true, ProductGroup = group,
            });
            await db.SaveChangesAsync();
        }

        using var anyone = factory.CreateClient();
        var google = await anyone.GetAsync("/api/v1/feeds/google/fa/IRR.xml");
        Assert.Equal(HttpStatusCode.OK, google.StatusCode);
        Assert.Equal("application/xml", google.Content.Headers.ContentType!.MediaType);
        var xml = await google.Content.ReadAsStringAsync();
        Assert.Contains("<g:id>FEED-1</g:id>", xml, StringComparison.Ordinal);
        Assert.Contains("<g:price>29990000 IRR</g:price>", xml, StringComparison.Ordinal);
        Assert.Contains("<g:sale_price>25890000 IRR</g:sale_price>", xml, StringComparison.Ordinal);
        // Without stock the product is listed as sold out.
        Assert.Contains("<g:availability>out_of_stock</g:availability>", xml, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync("/api/v1/feeds/google/de/IRR.xml")).StatusCode);

        // Torob refuses calls it did not sign; Emalls gets toman.
        using (var torob = new StringContent("""{"page": 1, "sort": "date_added_desc"}""", System.Text.Encoding.UTF8, "application/json"))
            Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.PostAsync("/api/v1/feeds/torob", torob)).StatusCode);
        using (var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = "emalls-token", ["page"] = "1", ["limit"] = "10" }))
        {
            var emalls = JsonElement.Parse(await (await anyone.PostAsync("/api/v1/feeds/emalls", form)).Content.ReadAsStringAsync());
            var product = emalls.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("page_unique").GetString() == "FEED-1");
            Assert.Equal((2_589_000L, 2_999_000L, "outofstock"), (product.GetProperty("current_price").GetInt64(), product.GetProperty("old_price").GetInt64(), product.GetProperty("availability").GetString()));
        }

        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(SettingsFactory.Email, SettingsFactory.Password, false))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/feeds")).StatusCode);
        var feeds = JsonElement.Parse(await admin.GetStringAsync("/api/v1/admin/feeds"));
        Assert.Equal(["google", "meta", "torob", "emalls"], feeds.EnumerateArray().Select(f => f.GetProperty("key").GetString()));
        Assert.All(feeds.EnumerateArray(), f => Assert.True(f.GetProperty("available").GetBoolean()));

        (await admin.PutAsJsonAsync("/api/v1/admin/feeds", new { off = GoogleOff })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync("/api/v1/feeds/google/fa/IRR.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync("/api/v1/feeds/meta/fa/IRR.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/v1/admin/feeds", new { off = UnknownOff })).StatusCode);
        (await admin.PutAsJsonAsync("/api/v1/admin/feeds", new { off = Array.Empty<string>() })).EnsureSuccessStatusCode();
    }
}
