using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Dashboard;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>The admin start page on PostgreSQL: signed-in staff only, every part for the Admin.</summary>
public sealed class DashboardApiTests(DashboardApiTests.DashboardFactory factory) : IClassFixture<DashboardApiTests.DashboardFactory>
{
    public sealed class DashboardFactory : ApiFactory
    {
        public const string Email = "dashboard-owner@shop.test";
        public const string Password = "dashboard pass 2026"; // test-only value for this throwaway database

        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Database:AdminEmail"] = Email,
            ["Database:AdminPassword"] = Password,
        };
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public async Task The_admin_sees_every_part_and_anonymous_visitors_nothing()
    {
        using var anyone = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/v1/admin/dashboard")).StatusCode);

        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(DashboardFactory.Email, DashboardFactory.Password, false))).EnsureSuccessStatusCode();
        var response = await admin.GetAsync("/api/v1/admin/dashboard");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var view = (await response.Content.ReadFromJsonAsync<DashboardView>(Json))!;

        Assert.Equal(DashboardService.ChartDays, view.Sales!.Days.Count);
        Assert.Equal(DateOnly.FromDateTime(DateTime.UtcNow), view.Sales.Days[^1].Date);
        Assert.NotNull(view.Orders);
        Assert.NotNull(view.Stock);
        Assert.Equal(0, view.ReviewsPending);
    }
}
