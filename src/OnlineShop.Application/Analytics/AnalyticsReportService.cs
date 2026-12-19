using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Analytics;

namespace OnlineShop.Application.Analytics;

/// <summary>Error codes of the analytics reports (translated by the web app under <c>admin.analyticsErrors</c>).</summary>
public static class AnalyticsErrors
{
    public const string RangeInvalid = "analytics.range_invalid";
}

public sealed record AnalyticsDay(DateOnly Day, long Views, long Visits, int Orders, decimal Sales);

/// <summary>A page (or referring site) with its views and visits; <paramref name="Title"/> = a product's name.</summary>
public sealed record AnalyticsTop(string Target, string? Title, long Views, long Visits);

/// <summary>
/// The shop's own statistics for a period of shop days: views, visits, placed orders, paid sales (invoiced, in the
/// base currency) and the conversion rate (orders per visit on the days that had visits, null without visits).
/// </summary>
public sealed record AnalyticsReport(
    DateOnly From,
    DateOnly To,
    string Currency,
    IReadOnlyList<AnalyticsDay> Days,
    long Views,
    long Visits,
    int Orders,
    decimal Sales,
    decimal? Conversion,
    IReadOnlyList<AnalyticsTop> Pages,
    IReadOnlyList<AnalyticsTop> Referrers);

/// <summary>Builds <see cref="AnalyticsReport"/> from the visit counters, orders and invoices.</summary>
public sealed class AnalyticsReportService(IApplicationDbContext db, StoreTime time, IOptions<StoreOptions> store)
{
    public const int MaxDays = 366;
    public const int TopCount = 10;

    private sealed record DayRow(DateOnly Day, long Views, long Visits);

    private sealed record TopRow(string Target, long Views, long Visits);

    private sealed record SaleRow(DateTime IssuedUtc, decimal Total, decimal Rate);

    private sealed record ProductName(long Number, string Name);

    /// <summary>The period from <paramref name="from"/> to <paramref name="to"/> (default: the last 30 shop days).</summary>
    public async Task<Result<AnalyticsReport>> GetAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default)
    {
        var last = to ?? time.Today;
        var first = from ?? last.AddDays(-29);
        if (first > last || last.DayNumber - first.DayNumber + 1 > MaxDays)
            return AppError.Validation(AnalyticsErrors.RangeInvalid, $"The period must run forward and span at most {MaxDays} days.");

        var counts = db.VisitCounts.AsNoTracking().Where(v => v.Day >= first && v.Day <= last);
        var days = await counts.Where(v => v.Kind == VisitKinds.Page)
            .GroupBy(v => v.Day).Select(g => new DayRow(g.Key, g.Sum(v => v.Views), g.Sum(v => v.Visits)))
            .ToListAsync(cancellationToken);
        var pages = await Top(counts.Where(v => v.Kind == VisitKinds.Page), byVisits: false, cancellationToken);
        var referrers = await Top(counts.Where(v => v.Kind == VisitKinds.Referrer), byVisits: true, cancellationToken);

        var start = time.StartUtc(first);
        var end = time.StartUtc(last.AddDays(1));
        var ordered = await db.Orders.AsNoTracking().Where(o => o.OrderedUtc >= start && o.OrderedUtc < end).Select(o => o.OrderedUtc).ToListAsync(cancellationToken);
        var sales = await db.Invoices.AsNoTracking().Where(i => i.IssuedUtc >= start && i.IssuedUtc < end)
            .Join(db.Orders.AsNoTracking(), i => i.OrderId, o => o.Id, (i, o) => new SaleRow(i.IssuedUtc, o.Total, o.ExchangeRate))
            .ToListAsync(cancellationToken);

        var numbers = pages.Select(p => p.Target.StartsWith("p/", StringComparison.Ordinal) && long.TryParse(p.Target[2..], out var n) ? n : 0).Where(n => n > 0).ToList();
        var names = numbers.Count == 0
            ? []
            : await db.Products.AsNoTracking().IgnoreQueryFilters().Where(p => numbers.Contains(p.PublicNumber))
                .Select(p => new ProductName(p.PublicNumber, p.Name)).ToListAsync(cancellationToken);

        return Build(first, last, store.Value.Currency, days.Select(d => (d.Day, d.Views, d.Visits)).ToList(), ordered.Select(time.DateOf).ToList(),
            sales.Select(s => (time.DateOf(s.IssuedUtc), AutomaticPostingService.ToBase(s.Total, s.Rate))).ToList(),
            pages.Select(p => new AnalyticsTop(p.Target, names.FirstOrDefault(n => $"p/{n.Number}" == p.Target)?.Name, p.Views, p.Visits)).ToList(),
            referrers.Select(r => new AnalyticsTop(r.Target, null, r.Views, r.Visits)).ToList());
    }

    /// <summary>Puts the figures together: every day of the period, totals and the conversion rate (pure).</summary>
    public static AnalyticsReport Build(
        DateOnly first,
        DateOnly last,
        string currency,
        IReadOnlyList<(DateOnly Day, long Views, long Visits)> visits,
        IReadOnlyList<DateOnly> orders,
        IReadOnlyList<(DateOnly Day, decimal Amount)> sales,
        IReadOnlyList<AnalyticsTop> pages,
        IReadOnlyList<AnalyticsTop> referrers)
    {
        ArgumentNullException.ThrowIfNull(visits);
        ArgumentNullException.ThrowIfNull(orders);
        ArgumentNullException.ThrowIfNull(sales);
        var days = new List<AnalyticsDay>();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var seen = visits.Where(v => v.Day == day).ToList();
            days.Add(new AnalyticsDay(day, seen.Sum(v => v.Views), seen.Sum(v => v.Visits), orders.Count(o => o == day), sales.Where(s => s.Day == day).Sum(s => s.Amount)));
        }
        var visitTotal = days.Sum(d => d.Visits);
        // Only days with visits: orders from before counting began (or while it was off) would inflate the rate.
        var countedOrders = days.Where(d => d.Visits > 0).Sum(d => d.Orders);
        return new AnalyticsReport(first, last, currency, days, days.Sum(d => d.Views), visitTotal, days.Sum(d => d.Orders), days.Sum(d => d.Sales),
            visitTotal == 0 ? null : Math.Round((decimal)countedOrders / visitTotal, 4), pages, referrers);
    }

    private static async Task<List<TopRow>> Top(IQueryable<VisitCount> rows, bool byVisits, CancellationToken cancellationToken)
    {
        // Anonymous types: EF orders by their members (not by a record built in the projection).
        var grouped = rows.GroupBy(v => v.Target).Select(g => new { Target = g.Key, Views = g.Sum(v => v.Views), Visits = g.Sum(v => v.Visits) });
        var top = await (byVisits ? grouped.OrderByDescending(t => t.Visits).ThenByDescending(t => t.Views) : grouped.OrderByDescending(t => t.Views).ThenByDescending(t => t.Visits))
            .ThenBy(t => t.Target).Take(TopCount).ToListAsync(cancellationToken);
        return top.Select(t => new TopRow(t.Target, t.Views, t.Visits)).ToList();
    }
}
