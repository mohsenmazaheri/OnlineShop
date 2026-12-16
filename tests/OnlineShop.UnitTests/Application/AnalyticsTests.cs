using FluentValidation.TestHelper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Analytics;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Analytics;
using OnlineShop.Infrastructure.Analytics;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class MarketingTagsTests
{
    [Fact]
    public void Ids_are_trimmed_upper_cased_and_the_matomo_address_closed()
    {
        Assert.Equal(new MarketingTags("GTM-AB12CD", "G-XYZ1234", "1234567890", "https://stats.shop.test/", "3"),
            MarketingTagRules.Normalize(new MarketingTags(" gtm-ab12cd ", "g-xyz1234", " 1234567890 ", " https://stats.shop.test ", "3")));
        Assert.Equal(MarketingTags.None, MarketingTagRules.Normalize(new MarketingTags(" ", "", null, null, " ")));
    }

    [Fact]
    public void Only_well_formed_ids_are_saved()
    {
        var validator = new MarketingTagsValidator();
        validator.TestValidate(new MarketingTags("gtm-ab12cd", "G-XYZ1234", "1234567890", "https://stats.shop.test", "3")).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(MarketingTags.None).ShouldNotHaveAnyValidationErrors();

        Assert.Contains(validator.TestValidate(new MarketingTags("GTM-<script>", null, null, null, null)).Errors, e => e.ErrorCode == MarketingTagErrors.GtmInvalid);
        Assert.Contains(validator.TestValidate(new MarketingTags(null, "UA-1234-1", null, null, null)).Errors, e => e.ErrorCode == MarketingTagErrors.Ga4Invalid);
        Assert.Contains(validator.TestValidate(new MarketingTags(null, null, "12ab", null, null)).Errors, e => e.ErrorCode == MarketingTagErrors.PixelInvalid);
        Assert.Contains(validator.TestValidate(new MarketingTags(null, null, null, "http://stats.shop.test/", "1")).Errors, e => e.ErrorCode == MarketingTagErrors.MatomoUrlInvalid);
        Assert.Contains(validator.TestValidate(new MarketingTags(null, null, null, "https://stats.shop.test/?x=1", "1")).Errors, e => e.ErrorCode == MarketingTagErrors.MatomoUrlInvalid);
        // Matomo needs both its address and its site id.
        Assert.Contains(validator.TestValidate(new MarketingTags(null, null, null, "https://stats.shop.test/", null)).Errors, e => e.ErrorCode == MarketingTagErrors.MatomoSiteInvalid);
        Assert.Contains(validator.TestValidate(new MarketingTags(null, null, null, null, "x")).Errors, e => e.ErrorCode == MarketingTagErrors.MatomoSiteInvalid);
    }
}

public sealed class PageViewServiceTests : IDisposable
{
    private const string Browser = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/140.0";
    private readonly SqliteTestDatabase _database = new();
    private readonly StoreOptions _store = new() { DefaultLocale = "fa", Locales = "fa,en" };

    public void Dispose() => _database.Dispose();

    private PageViewService Service(OnlineShop.Infrastructure.Persistence.AppDbContext db) =>
        new(new VisitCounter(db), TestStoreSettings.Time(_database.Clock), Options.Create(_store));

    [Theory]
    [InlineData("/fa", "/")]
    [InlineData("/fa/", "/")]
    [InlineData("/en/p/1006/blue-lamp?ref=x", "p/1006")]
    [InlineData("/fa/c/Phones/android", "c/phones/android")]
    [InlineData("/fa/search?q=secret", "search")]
    [InlineData("/fa/account/orders", null)]
    [InlineData("/fa/admin", null)]
    [InlineData("/fa/order/1001", null)]
    [InlineData("/fa/p/abc", null)]
    [InlineData("/xx/c/phones", null)]
    [InlineData("fa/c", null)]
    [InlineData("", null)]
    public void Pages_are_counted_without_language_query_or_slug(string path, string? target) =>
        Assert.Equal(target, PageViewService.PageTarget(path, ["fa", "en"]));

    [Theory]
    [InlineData("https://www.Google.com/search?q=x", "google.com")]
    [InlineData("http://t.me/shop", "t.me")]
    [InlineData("android-app://com.google.android.gm/", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Referrers_are_kept_as_their_host(string? referrer, string? host) =>
        Assert.Equal(host, PageViewService.ReferrerHost(referrer));

    [Fact]
    public async Task Views_and_visits_add_up_per_day_and_bots_are_left_out()
    {
        await using var db = _database.CreateContext();
        var views = Service(db);

        Assert.True(await views.RecordAsync(new PageViewRequest("/fa", "https://www.google.com/", Landing: true), Browser, "shop.test"));
        Assert.True(await views.RecordAsync(new PageViewRequest("/fa", null, Landing: true), Browser, "shop.test"));
        // A navigation inside the shop, and a reload of a page reached from the shop: views, not visits.
        Assert.True(await views.RecordAsync(new PageViewRequest("/fa/p/1006/lamp", "https://www.google.com/", Landing: false), Browser, "shop.test"));
        Assert.True(await views.RecordAsync(new PageViewRequest("/fa", "https://shop.test/fa/c/x", Landing: true), Browser, "shop.test"));
        Assert.False(await views.RecordAsync(new PageViewRequest("/fa", null, Landing: true), "Googlebot/2.1 (+http://www.google.com/bot.html)", "shop.test"));
        Assert.False(await views.RecordAsync(new PageViewRequest("/fa", null, Landing: true), "", "shop.test"));
        Assert.False(await views.RecordAsync(new PageViewRequest("/fa/account", null, Landing: true), Browser, "shop.test"));

        var rows = await db.VisitCounts.AsNoTracking().OrderBy(v => v.Kind).ThenBy(v => v.Target).ToListAsync();
        var day = DateOnly.FromDateTime(_database.Clock.GetUtcNow().UtcDateTime);
        Assert.Equal(
            [(day, VisitKinds.Page, "/", 3L, 2L), (day, VisitKinds.Page, "p/1006", 1L, 0L), (day, VisitKinds.Referrer, "google.com", 1L, 1L)],
            rows.Select(r => (r.Day, r.Kind, r.Target, r.Views, r.Visits)));
    }
}

public sealed class AnalyticsReportTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Every_day_is_listed_with_totals_and_the_conversion_rate()
    {
        var first = new DateOnly(2026, 3, 1);
        var report = AnalyticsReportService.Build(first, first.AddDays(2), "EUR",
            [(first, 40L, 10L), (first.AddDays(2), 20L, 10L)],
            [first, first, first.AddDays(1), first.AddDays(2)],
            [(first, 12.5m), (first.AddDays(1), 7.5m)],
            [], []);

        Assert.Equal([(40L, 10L, 2, 12.5m), (0L, 0L, 1, 7.5m), (20L, 10L, 1, 0m)], report.Days.Select(d => (d.Views, d.Visits, d.Orders, d.Sales)));
        // The order on the day without counted visits is in the total but not in the rate.
        Assert.Equal((60L, 20L, 4, 20m, 0.15m), (report.Views, report.Visits, report.Orders, report.Sales, report.Conversion));
        Assert.Null(AnalyticsReportService.Build(first, first, "EUR", [], [first], [], [], []).Conversion);
    }

    [Fact]
    public async Task The_report_names_product_pages_and_ranks_referrers_by_visits()
    {
        await using var db = _database.CreateContext();
        var today = DateOnly.FromDateTime(_database.Clock.GetUtcNow().UtcDateTime);
        db.VisitCounts.AddRange(
            new VisitCount { Day = today, Kind = VisitKinds.Page, Target = "/", Views = 5, Visits = 4 },
            new VisitCount { Day = today.AddDays(-1), Kind = VisitKinds.Page, Target = "p/42", Views = 9, Visits = 1 },
            new VisitCount { Day = today.AddDays(-40), Kind = VisitKinds.Page, Target = "old", Views = 99, Visits = 99 },
            new VisitCount { Day = today, Kind = VisitKinds.Referrer, Target = "t.me", Views = 1, Visits = 1 },
            new VisitCount { Day = today, Kind = VisitKinds.Referrer, Target = "google.com", Views = 3, Visits = 3 });
        await db.SaveChangesAsync();

        var reports = new AnalyticsReportService(db, TestStoreSettings.Time(_database.Clock), Options.Create(new StoreOptions { Currency = "EUR" }));
        var report = (await reports.GetAsync(null, null)).Value;

        Assert.Equal((today.AddDays(-29), today, 30), (report.From, report.To, report.Days.Count));
        Assert.Equal((14L, 5L), (report.Views, report.Visits));
        Assert.Equal(["p/42", "/"], report.Pages.Select(p => p.Target));
        Assert.Equal(["google.com", "t.me"], report.Referrers.Select(r => r.Target));

        Assert.Equal(AnalyticsErrors.RangeInvalid, (await reports.GetAsync(today, today.AddDays(-1))).Error!.Code);
        Assert.Equal(AnalyticsErrors.RangeInvalid, (await reports.GetAsync(today.AddDays(-400), today)).Error!.Code);
    }
}
