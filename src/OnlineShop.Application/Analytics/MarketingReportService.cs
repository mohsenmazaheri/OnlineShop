using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Analytics;
using OnlineShop.Domain.Sales;

namespace OnlineShop.Application.Analytics;

/// <summary>Orders that came through one channel (or campaign): placed, paid, and the paid ones' total in the base currency.</summary>
public sealed record ChannelRow(TrafficChannel Channel, int Orders, int PaidOrders, decimal Sales);

public sealed record CampaignRow(string? Source, string? Medium, string? Campaign, TrafficChannel Channel, int Orders, int PaidOrders, decimal Sales);

/// <summary>Sales per channel and campaign for orders placed in a period, by the first or the last touch.</summary>
public sealed record ChannelReport(DateOnly From, DateOnly To, string Currency, bool FirstTouch, int Orders, int PaidOrders, decimal Sales,
    IReadOnlyList<ChannelRow> Channels, IReadOnlyList<CampaignRow> Campaigns);

public sealed record SearchTermRow(string Locale, string Term, int Searches, int ZeroResults, DateTime LastSearchedUtc);

/// <summary>What customers search for: the most searched phrases and those that found nothing (since counting began).</summary>
public sealed record SearchTermsReport(int Terms, long Searches, long ZeroResults, IReadOnlyList<SearchTermRow> Top, IReadOnlyList<SearchTermRow> NotFound);

/// <summary>The marketing reports: sales by channel and campaign, and the search phrases.</summary>
public sealed class MarketingReportService(IApplicationDbContext db, StoreTime time, IOptions<StoreOptions> store)
{
    public const int CampaignCount = 30;
    public const int TermCount = 50;

    /// <summary>Orders count as paid once paid and not canceled (shipped and completed ones too).</summary>
    private static readonly OrderStatus[] Paid = [OrderStatus.Paid, OrderStatus.Shipped, OrderStatus.Completed];

    /// <summary>
    /// Orders and sales per channel and campaign in shop days (the last 30 by default), by the first or the last touch;
    /// a period backwards or longer than the analytics limit answers <c>analytics.range_invalid</c>.
    /// </summary>
    public async Task<Result<ChannelReport>> ChannelsAsync(DateOnly? from, DateOnly? to, bool firstTouch, CancellationToken cancellationToken = default)
    {
        var last = to ?? time.Today;
        var first = from ?? last.AddDays(-29);
        if (first > last || last.DayNumber - first.DayNumber + 1 > AnalyticsReportService.MaxDays)
            return AppError.Validation(AnalyticsErrors.RangeInvalid, $"The period must run forward and span at most {AnalyticsReportService.MaxDays} days.");
        var start = time.StartUtc(first);
        var end = time.StartUtc(last.AddDays(1));
        var orders = db.Orders.AsNoTracking().Where(o => o.OrderedUtc >= start && o.OrderedUtc < end);
        var rows = firstTouch
            ? await orders.Select(o => new { Channel = o.FirstChannel, Source = o.FirstSource, Medium = o.FirstMedium, Campaign = o.FirstCampaign, o.Status, o.Total, o.ExchangeRate }).ToListAsync(cancellationToken)
            : await orders.Select(o => new { Channel = o.LastChannel, Source = o.LastSource, Medium = o.LastMedium, Campaign = o.LastCampaign, o.Status, o.Total, o.ExchangeRate }).ToListAsync(cancellationToken);
        return Build(first, last, store.Value.Currency, firstTouch,
            rows.Select(r => new OrderTouch(r.Channel, r.Source, r.Medium, r.Campaign, Paid.Contains(r.Status), AutomaticPostingService.ToBase(r.Total, r.ExchangeRate))).ToList());
    }

    /// <summary>One order for <see cref="Build"/>: its touch, whether it is paid and its total in the base currency.</summary>
    public sealed record OrderTouch(TrafficChannel Channel, string? Source, string? Medium, string? Campaign, bool Paid, decimal Total);

    /// <summary>Groups the orders (pure): every channel with orders, the biggest first; campaigns with a utm source or name.</summary>
    public static ChannelReport Build(DateOnly first, DateOnly last, string currency, bool firstTouch, IReadOnlyList<OrderTouch> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);
        static (int Orders, int PaidOrders, decimal Sales) Sum(IEnumerable<OrderTouch> group)
        {
            var list = group.ToList();
            return (list.Count, list.Count(o => o.Paid), list.Where(o => o.Paid).Sum(o => o.Total));
        }
        var channels = orders.GroupBy(o => o.Channel)
            .Select(g => (Channel: g.Key, Sum: Sum(g)))
            .OrderByDescending(c => c.Sum.Sales).ThenByDescending(c => c.Sum.Orders).ThenBy(c => c.Channel)
            .Select(c => new ChannelRow(c.Channel, c.Sum.Orders, c.Sum.PaidOrders, c.Sum.Sales)).ToList();
        var campaigns = orders.Where(o => o.Source is not null || o.Campaign is not null)
            .GroupBy(o => (o.Source, o.Medium, o.Campaign, o.Channel))
            .Select(g => (g.Key, Sum: Sum(g)))
            .OrderByDescending(c => c.Sum.Sales).ThenByDescending(c => c.Sum.Orders).Take(CampaignCount)
            .Select(c => new CampaignRow(c.Key.Source, c.Key.Medium, c.Key.Campaign, c.Key.Channel, c.Sum.Orders, c.Sum.PaidOrders, c.Sum.Sales)).ToList();
        var total = Sum(orders);
        return new ChannelReport(first, last, currency, firstTouch, total.Orders, total.PaidOrders, total.Sales, channels, campaigns);
    }

    /// <summary>The phrases of one language (or all), the most searched and those that found nothing.</summary>
    public async Task<SearchTermsReport> SearchTermsAsync(string? locale, CancellationToken cancellationToken = default)
    {
        var terms = db.SearchTermStats.AsNoTracking();
        if (!string.IsNullOrEmpty(locale)) terms = terms.Where(t => t.Locale == locale);
        var count = await terms.CountAsync(cancellationToken);
        var searches = count == 0 ? 0 : await terms.SumAsync(t => (long)t.Searches, cancellationToken);
        var zero = count == 0 ? 0 : await terms.SumAsync(t => (long)t.ZeroResults, cancellationToken);
        var top = await terms.OrderByDescending(t => t.Searches).ThenByDescending(t => t.LastSearchedUtc).Take(TermCount)
            .Select(t => new { t.Locale, t.Term, t.Searches, t.ZeroResults, t.LastSearchedUtc }).ToListAsync(cancellationToken);
        var none = await terms.Where(t => t.ZeroResults > 0).OrderByDescending(t => t.ZeroResults).ThenByDescending(t => t.LastSearchedUtc).Take(TermCount)
            .Select(t => new { t.Locale, t.Term, t.Searches, t.ZeroResults, t.LastSearchedUtc }).ToListAsync(cancellationToken);
        return new SearchTermsReport(count, searches, zero,
            top.Select(t => new SearchTermRow(t.Locale, t.Term, t.Searches, t.ZeroResults, t.LastSearchedUtc)).ToList(),
            none.Select(t => new SearchTermRow(t.Locale, t.Term, t.Searches, t.ZeroResults, t.LastSearchedUtc)).ToList());
    }
}
