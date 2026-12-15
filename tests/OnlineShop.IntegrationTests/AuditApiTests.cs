using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Audit;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Audit;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>The audit log on PostgreSQL: a staff change through the admin API is recorded with its request and values.</summary>
public sealed class AuditApiTests(AuditApiTests.AuditFactory factory) : IClassFixture<AuditApiTests.AuditFactory>
{
    public sealed class AuditFactory : ApiFactory
    {
        public const string Email = "audit-owner@shop.test";
        public const string Password = "audit pass 2026"; // test-only value for this throwaway database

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
    public async Task A_category_saved_by_the_admin_appears_in_the_log()
    {
        using var anyone = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/audit")).StatusCode);

        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(AuditFactory.Email, AuditFactory.Password, false))).EnsureSuccessStatusCode();
        var category = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync("/api/v1/admin/catalog/categories",
            new SaveCatalogNodeRequest([new LocalizedText("fa", "دفتر ممیزی", null, null), new LocalizedText("en", "Audit notebooks", null, null)])));

        var page = await ReadAsync<AuditPage>(await admin.GetAsync($"/api/v1/admin/audit?entity=Category&q={category.Id}"));

        var entry = Assert.Single(page.Items);
        Assert.Equal((AuditAction.Created, "دفتر ممیزی", "POST /api/v1/admin/catalog/categories"), (entry.Action, entry.Label, entry.Request));
        Assert.Contains(entry.Changes, c => c.Property == "Translations[en].Name" && c.After == "Audit notebooks");
        Assert.Contains("Category", page.EntityTypes);
        Assert.NotNull(entry.ActorName);
    }
}
