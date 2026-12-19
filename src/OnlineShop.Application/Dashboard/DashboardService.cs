using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounting;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Common;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Sales;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Dashboard;

/// <summary>
/// Figures for the admin start page. Sales are invoiced orders (an order counts on the day it was paid), converted
/// with the order's rate like the books; days are UTC days. Only the parts the given permissions allow are read.
/// </summary>
public sealed class DashboardService(IApplicationDbContext db, IOptions<StoreOptions> store, StoreTime time)
{
    public const int ChartDays = 30;
    public const int TopProductCount = 5;
    public const int RecentOrderCount = 6;

    /// <summary>Permissions that open at least one part of the dashboard.</summary>
    public static IReadOnlyList<string> Parts { get; } =
        [Permissions.ReportsView, Permissions.OrdersView, Permissions.InventoryView, Permissions.ReviewsModerate];

    /// <summary>The dashboard's parts the staff member may see; each part without its permission is null.</summary>
    public async Task<DashboardView> GetAsync(IReadOnlySet<string> permissions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        var sales = permissions.Contains(Permissions.ReportsView) ? await SalesAsync(cancellationToken) : null;
        var orders = permissions.Contains(Permissions.OrdersView) ? await OrdersAsync(cancellationToken) : null;
        var stock = permissions.Contains(Permissions.InventoryView) ? await StockAsync(cancellationToken) : null;
        int? reviews = permissions.Contains(Permissions.ReviewsModerate)
            ? await db.ProductReviews.CountAsync(r => r.Status == ReviewStatus.Pending, cancellationToken)
            : null;
        return new DashboardView(sales, orders, stock, reviews);
    }

    private sealed record SaleRow(Guid OrderId, DateTime IssuedUtc, decimal Total, decimal Rate);

    private sealed record ItemRow(Guid ProductId, long ProductNumber, string Name, decimal UnitPrice, int Quantity, decimal Rate, DateTime IssuedUtc);

    private sealed record RefundRow(decimal Amount, decimal Rate);

    private async Task<DashboardSales> SalesAsync(CancellationToken cancellationToken)
    {
        // Days are the shop's days (its time zone, UTC until the admin chooses one).
        var today = time.Today;
        var chartStart = today.AddDays(1 - ChartDays);
        var previousStart = chartStart.AddDays(-ChartDays);
        var from = time.StartUtc(previousStart);
        var since = time.StartUtc(chartStart);

        var sales = await db.Invoices.AsNoTracking()
            .Where(i => i.IssuedUtc >= from)
            .Join(db.Orders.AsNoTracking(), i => i.OrderId, o => o.Id, (i, o) => new SaleRow(o.Id, i.IssuedUtc, o.Total, o.ExchangeRate))
            .ToListAsync(cancellationToken);
        var items = await db.Invoices.AsNoTracking()
            .Where(i => i.IssuedUtc >= since)
            .Join(db.Orders.AsNoTracking(), i => i.OrderId, o => o.Id, (i, o) => new { i.IssuedUtc, o.Id, o.ExchangeRate })
            .Join(db.OrderItems.AsNoTracking(), x => x.Id, it => it.OrderId,
                (x, it) => new ItemRow(it.ProductId, it.ProductNumber, it.ProductName, it.UnitPrice, it.Quantity, x.ExchangeRate, x.IssuedUtc))
            .ToListAsync(cancellationToken);
        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.CreatedUtc >= since)
            .Join(db.Orders.AsNoTracking(), r => r.OrderId, o => o.Id, (r, o) => new RefundRow(r.Amount, o.ExchangeRate))
            .ToListAsync(cancellationToken);

        return Summarize(store.Value.Currency, today, sales.Select(s => (time.DateOf(s.IssuedUtc), AutomaticPostingService.ToBase(s.Total, s.Rate))).ToList(),
            items.Select(i => (i.ProductId, i.ProductNumber, i.Name, i.Quantity, AutomaticPostingService.ToBase(i.UnitPrice * i.Quantity, i.Rate), i.IssuedUtc)).ToList(),
            refunds.Sum(r => AutomaticPostingService.ToBase(r.Amount, r.Rate)));
    }

    /// <summary>
    /// The sales part from invoiced amounts already in the base currency (pure): today, the last <see cref="ChartDays"/>
    /// days including today, the same span before, a point for every day and the best sellers (newest name wins).
    /// </summary>
    public static DashboardSales Summarize(
        string currency,
        DateOnly today,
        IReadOnlyList<(DateOnly Day, decimal Amount)> sales,
        IReadOnlyList<(Guid ProductId, long Number, string Name, int Quantity, decimal Revenue, DateTime IssuedUtc)> items,
        decimal refunds)
    {
        ArgumentNullException.ThrowIfNull(sales);
        ArgumentNullException.ThrowIfNull(items);
        var chartStart = today.AddDays(1 - ChartDays);
        var previousStart = chartStart.AddDays(-ChartDays);
        var recent = sales.Where(s => s.Day >= chartStart && s.Day <= today).ToList();
        var byDay = recent.GroupBy(s => s.Day).ToDictionary(g => g.Key, g => (Sum: g.Sum(s => s.Amount), Count: g.Count()));
        var days = Enumerable.Range(0, ChartDays).Select(i => chartStart.AddDays(i))
            .Select(d => byDay.TryGetValue(d, out var v) ? new DashboardDay(d, v.Sum, v.Count) : new DashboardDay(d, 0, 0))
            .ToList();
        var last30 = recent.Sum(s => s.Amount);
        var top = items
            .GroupBy(i => i.ProductId)
            .Select(g =>
            {
                var newest = g.MaxBy(i => i.IssuedUtc);
                return new TopProduct(g.Key, newest.Number, newest.Name, g.Sum(i => i.Quantity), g.Sum(i => i.Revenue));
            })
            .OrderByDescending(t => t.Revenue).ThenByDescending(t => t.Quantity).ThenBy(t => t.ProductNumber)
            .Take(TopProductCount)
            .ToList();
        return new DashboardSales(
            currency,
            byDay.TryGetValue(today, out var t) ? t.Sum : 0,
            byDay.TryGetValue(today, out var c) ? c.Count : 0,
            last30,
            recent.Count,
            sales.Where(s => s.Day >= previousStart && s.Day < chartStart).Sum(s => s.Amount),
            recent.Count == 0 ? 0 : Math.Round(last30 / recent.Count, 2, MidpointRounding.AwayFromZero),
            refunds,
            days,
            top);
    }

    private async Task<DashboardOrders> OrdersAsync(CancellationToken cancellationToken)
    {
        var orders = db.Orders.AsNoTracking();
        var recent = await orders.OrderByDescending(o => o.OrderedUtc).ThenByDescending(o => o.Number).Take(RecentOrderCount)
            .Select(o => new { o.Number, o.OrderedUtc, o.RecipientName, o.Status, o.Total, o.Currency })
            .ToListAsync(cancellationToken);
        var symbols = await OrderQueries.SymbolsAsync(db, cancellationToken);
        return new DashboardOrders(
            await orders.CountAsync(o => o.Status == OrderStatus.Pending, cancellationToken),
            await orders.CountAsync(o => o.Status == OrderStatus.Paid && !o.IsPickup, cancellationToken),
            await orders.CountAsync(o => o.Status == OrderStatus.Paid && o.IsPickup, cancellationToken),
            await db.ReturnRequests.CountAsync(r => r.Status == ReturnStatus.Requested, cancellationToken),
            await db.ReturnRequests.CountAsync(r => r.Status == ReturnStatus.Approved, cancellationToken),
            recent.Select(o => new RecentOrder(o.Number, o.OrderedUtc, o.RecipientName, o.Status, o.Total, o.Currency, symbols.GetValueOrDefault(o.Currency))).ToList());
    }

    private async Task<DashboardStock> StockAsync(CancellationToken cancellationToken)
    {
        var outOfStock = await db.Products.CountAsync(p => p.IsPublished && !p.Variants.Any() && p.Stock - p.Reserved <= 0, cancellationToken)
            + await db.ProductVariants.CountAsync(v => !v.Product.IsDeleted && v.Product.IsPublished && v.Stock - v.Reserved <= 0, cancellationToken);
        return new DashboardStock(await StockAlerts.LowStockCountAsync(db, cancellationToken), outOfStock);
    }
}
