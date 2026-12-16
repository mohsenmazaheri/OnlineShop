using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Analytics;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Analytics;
using OnlineShop.Domain.Sales;
using OnlineShop.Domain.Search;
using OnlineShop.Domain.Seo;
using OnlineShop.Infrastructure.Analytics;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class AttributionTests
{
    [Theory]
    [InlineData("google", "cpc", null, null, TrafficChannel.Paid)]
    [InlineData("newsletter", "email", "spring", null, TrafficChannel.Email)]
    [InlineData("instagram", "social", null, null, TrafficChannel.Social)]
    [InlineData("instagram", null, null, null, TrafficChannel.Social)]
    [InlineData("partner", "banner-x", "spring", null, TrafficChannel.Campaign)]
    [InlineData(null, null, "spring", null, TrafficChannel.Campaign)]
    [InlineData(null, null, null, "google.de", TrafficChannel.Organic)]
    [InlineData(null, null, null, "search.brave.com", TrafficChannel.Organic)]
    [InlineData(null, null, null, "l.facebook.com", TrafficChannel.Social)]
    [InlineData(null, null, null, "t.me", TrafficChannel.Social)]
    [InlineData(null, null, null, "blog.example.com", TrafficChannel.Referral)]
    [InlineData(null, null, null, null, TrafficChannel.Direct)]
    public void The_channel_comes_from_the_medium_then_the_site(string? source, string? medium, string? campaign, string? referrer, TrafficChannel channel) =>
        Assert.Equal(channel, Attribution.Classify(source, medium, campaign, referrer));

    [Fact]
    public void Touches_are_cleaned_and_never_refused()
    {
        var touch = Attribution.Clean(new TouchInput(" Google ", "CPC", new string('x', 150) + "\u0007", "https://www.Google.com/search?q=secret"), "shop.test")!;
        Assert.Equal(("google", "cpc", 100, "google.com", TrafficChannel.Paid), (touch.Source, touch.Medium, touch.Campaign!.Length, touch.Referrer, touch.Channel));

        // The shop itself is not a referrer; junk is dropped; nothing left is a direct visit.
        Assert.Null(Attribution.Clean(new TouchInput(" ", null, "", "https://www.shop.test/fa"), "shop.test"));
        Assert.Null(Attribution.Clean(new TouchInput(null, null, null, "not a host"), "shop.test"));
    }

    [Fact]
    public void Orders_get_both_touches_or_unknown()
    {
        var order = new Order();
        Attribution.Apply(order, new AttributionInput(new TouchInput(null, null, null, "google.com"), new TouchInput("news", "email", "may", null)), "shop.test");
        Assert.Equal((TrafficChannel.Organic, "google.com", TrafficChannel.Email, "news", "may"),
            (order.FirstChannel, order.FirstReferrer, order.LastChannel, order.LastSource, order.LastCampaign));

        // Only a direct first visit: the last touch is the first.
        Attribution.Apply(order, new AttributionInput(null, null), "shop.test");
        Assert.Equal((TrafficChannel.Direct, TrafficChannel.Direct, null), (order.FirstChannel, order.LastChannel, order.LastSource));

        // Nothing kept by the browser.
        Attribution.Apply(order, null, "shop.test");
        Assert.Equal((TrafficChannel.Unknown, TrafficChannel.Unknown), (order.FirstChannel, order.LastChannel));
    }
}

public sealed class NotFoundLogTests : IDisposable
{
    private const string Browser = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/140.0";
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private NotFoundLog Log(OnlineShop.Infrastructure.Persistence.AppDbContext db) => new(new VisitCounter(db), db, _database.Clock);

    [Theory]
    [InlineData("/fa/p/999/old?utm_source=x#top", "/fa/p/999/old")]
    [InlineData("/fa/c/%D9%84%D9%BE/", "/fa/c/لپ")]
    [InlineData("/", "/")]
    [InlineData("/api/v1/x", null)]
    [InlineData("/_next/static/x.js", null)]
    [InlineData("//evil.test/x", null)]
    [InlineData("fa/x", null)]
    [InlineData("/fa/%E0%A4%A", "/fa/%E0%A4%A")]
    public void Addresses_are_kept_like_redirects_store_them(string path, string? clean) =>
        Assert.Equal(clean, NotFoundLog.CleanPath(path));

    [Theory]
    [InlineData("https://shop.test/fa/blog/x?y=1", "/fa/blog/x")]
    [InlineData("https://www.google.com/search?q=private", "google.com")]
    [InlineData("", null)]
    public void Referrers_are_the_shop_page_or_the_other_host(string referrer, string? kept) =>
        Assert.Equal(kept, NotFoundLog.CleanReferrer(referrer, "shop.test"));

    [Fact]
    public async Task Hits_add_up_bots_are_ignored_and_the_report_shows_redirects()
    {
        await using var db = _database.CreateContext();
        var log = Log(db);
        Assert.True(await log.RecordAsync(new NotFoundRequest("/fa/p/9/old", "https://shop.test/fa/blog/a"), Browser, "shop.test"));
        Assert.True(await log.RecordAsync(new NotFoundRequest("/fa/p/9/old/", "https://www.bing.com/"), Browser, "shop.test"));
        Assert.True(await log.RecordAsync(new NotFoundRequest("/fa/gone", null), Browser, "shop.test"));
        Assert.False(await log.RecordAsync(new NotFoundRequest("/fa/x", null), "Googlebot/2.1", "shop.test"));
        Assert.False(await log.RecordAsync(new NotFoundRequest("/api/v1/x", null), Browser, "shop.test"));
        db.Redirects.Add(new Redirect { FromPath = "/fa/gone", ToPath = "/fa", Kind = RedirectKind.Permanent });
        await db.SaveChangesAsync();

        var rows = await log.ListAsync();
        Assert.Equal([("/fa/p/9/old", 2L, "bing.com", false), ("/fa/gone", 1L, (string?)null, true)], rows.Select(r => (r.Path, r.Hits, r.LastReferrer, r.HasRedirect)));

        Assert.Equal(1, await log.DeleteAsync("/fa/gone"));
        _database.Clock.Advance(TimeSpan.FromDays(NotFoundLog.KeepDays + 1));
        Assert.True(await log.RecordAsync(new NotFoundRequest("/fa/new", null), Browser, "shop.test"));
        Assert.Equal(1, await log.PruneAsync());
        Assert.Equal(["/fa/new"], (await log.ListAsync()).Select(r => r.Path));
    }

    [Fact]
    public async Task New_addresses_stop_at_the_cap_but_known_ones_still_count()
    {
        await using var db = _database.CreateContext();
        var counter = new VisitCounter(db);
        var now = _database.Clock.GetUtcNow().UtcDateTime;
        await counter.AddAsync("/a", null, now, cap: 1);
        await counter.AddAsync("/b", null, now, cap: 1);
        await counter.AddAsync("/a", "google.com", now, cap: 1);

        Assert.Equal([("/a", 2L, "google.com")], await db.NotFoundHits.AsNoTracking().Select(h => ValueTuple.Create(h.Path, h.Hits, h.LastReferrer)).ToListAsync());
    }
}

public sealed class MarketingReportTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Channels_and_campaigns_are_summed_paid_orders_only_in_sales()
    {
        var day = new DateOnly(2026, 3, 1);
        var report = MarketingReportService.Build(day, day, "EUR", false,
        [
            new(TrafficChannel.Paid, "google", "cpc", "spring", true, 100m),
            new(TrafficChannel.Paid, "google", "cpc", "spring", false, 70m),
            new(TrafficChannel.Organic, null, null, null, true, 40m),
            new(TrafficChannel.Unknown, null, null, null, true, 10m),
        ]);

        Assert.Equal((4, 3, 150m), (report.Orders, report.PaidOrders, report.Sales));
        Assert.Equal([(TrafficChannel.Paid, 2, 1, 100m), (TrafficChannel.Organic, 1, 1, 40m), (TrafficChannel.Unknown, 1, 1, 10m)],
            report.Channels.Select(c => (c.Channel, c.Orders, c.PaidOrders, c.Sales)));
        Assert.Equal([("google", "cpc", "spring", 2, 100m)], report.Campaigns.Select(c => (c.Source, c.Medium, c.Campaign, c.Orders, c.Sales)));
    }

    [Fact]
    public async Task Orders_of_the_period_are_read_by_first_or_last_touch_in_the_base_currency()
    {
        await using var db = _database.CreateContext();
        var now = _database.Clock.GetUtcNow().UtcDateTime;
        db.Orders.AddRange(
            new Order { Number = 1001, OrderedUtc = now, Locale = "en", Currency = "USD", ExchangeRate = 2, Total = 50, Status = OrderStatus.Paid,
                FirstChannel = TrafficChannel.Organic, LastChannel = TrafficChannel.Email, LastSource = "news" },
            new Order { Number = 1002, OrderedUtc = now, Locale = "en", Currency = "EUR", Total = 30, Status = OrderStatus.Canceled,
                FirstChannel = TrafficChannel.Direct, LastChannel = TrafficChannel.Direct },
            new Order { Number = 1003, OrderedUtc = now.AddDays(-45), Locale = "en", Currency = "EUR", Total = 99, Status = OrderStatus.Completed,
                LastChannel = TrafficChannel.Paid });
        await db.SaveChangesAsync();
        var reports = new MarketingReportService(db, TestStoreSettings.Time(_database.Clock), Options.Create(new StoreOptions { Currency = "EUR" }));

        var last = (await reports.ChannelsAsync(null, null, firstTouch: false)).Value;
        Assert.Equal([(TrafficChannel.Email, 1, 25m), (TrafficChannel.Direct, 0, 0m)], last.Channels.Select(c => (c.Channel, c.PaidOrders, c.Sales)));
        Assert.Equal(["news"], last.Campaigns.Select(c => c.Source));

        var first = (await reports.ChannelsAsync(null, null, firstTouch: true)).Value;
        Assert.Equal([TrafficChannel.Organic, TrafficChannel.Direct], first.Channels.Select(c => c.Channel));
        Assert.True(first.FirstTouch);
        var today = DateOnly.FromDateTime(now);
        Assert.Equal(AnalyticsErrors.RangeInvalid, (await reports.ChannelsAsync(today, today.AddDays(-1), false)).Error!.Code);
    }

    [Fact]
    public async Task Search_phrases_are_ranked_and_the_ones_without_results_listed()
    {
        await using var db = _database.CreateContext();
        var now = _database.Clock.GetUtcNow().UtcDateTime;
        db.SearchTermStats.AddRange(
            new SearchTermStat { Locale = "fa", Term = "گوشی", Searches = 9, ZeroResults = 0, LastSearchedUtc = now },
            new SearchTermStat { Locale = "fa", Term = "ایرپاد", Searches = 4, ZeroResults = 4, LastSearchedUtc = now },
            new SearchTermStat { Locale = "en", Term = "lamp", Searches = 2, ZeroResults = 1, LastSearchedUtc = now });
        await db.SaveChangesAsync();
        var reports = new MarketingReportService(db, TestStoreSettings.Time(_database.Clock), Options.Create(new StoreOptions()));

        var all = await reports.SearchTermsAsync(null);
        Assert.Equal((3, 15L, 5L), (all.Terms, all.Searches, all.ZeroResults));
        Assert.Equal(["گوشی", "ایرپاد", "lamp"], all.Top.Select(t => t.Term));
        Assert.Equal(["ایرپاد", "lamp"], all.NotFound.Select(t => t.Term));

        var fa = await reports.SearchTermsAsync("fa");
        Assert.Equal(["ایرپاد"], fa.NotFound.Select(t => t.Term));
        Assert.Equal(0, (await reports.SearchTermsAsync("de")).Terms);
    }
}
