using Microsoft.Extensions.Options;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Common;
using OnlineShop.Application.Dashboard;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Inventory;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class DashboardServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private readonly SqliteTestDatabase _database = new(Now);
    private readonly StoreOptions _store = new() { Currency = "EUR" };
    private long _number = 1000;
    private long _invoice;

    public void Dispose() => _database.Dispose();

    private DashboardService Dashboard(AppDbContext db) => new(db, Options.Create(_store), TestStoreSettings.Time(_database.Clock));

    private static HashSet<string> All => Permissions.All.ToHashSet(StringComparer.Ordinal);

    private async Task<Order> OrderAsync(AppDbContext db, Product product, OrderStatus status, DateTime orderedUtc, decimal unitPrice, int quantity,
        string currency = "EUR", decimal rate = 1, DateTime? paidUtc = null, bool pickup = false)
    {
        var order = new Order
        {
            Number = ++_number, OrderedUtc = orderedUtc, Locale = "en", Status = status, RecipientName = $"Buyer {_number}", PhoneNumber = "+491234",
            ShippingMethodName = "Post", IsPickup = pickup, Currency = currency, ExchangeRate = rate, Subtotal = unitPrice * quantity, Total = unitPrice * quantity,
            Items = { new OrderItem { ProductId = product.Id, ProductNumber = product.PublicNumber, ProductName = product.Name, Sku = product.SKU, UnitPrice = unitPrice, Quantity = quantity } },
        };
        db.Orders.Add(order);
        if (paidUtc is { } paid)
            db.Invoices.Add(new Invoice { Number = ++_invoice, OrderId = order.Id, IssuedUtc = paid, SellerName = "Shop" });
        await db.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task Sales_count_invoiced_orders_in_the_base_currency_by_day()
    {
        await using var db = _database.CreateContext();
        var phone = await TestData.SaveProductAsync(db, "PHONE");
        var case_ = await TestData.SaveProductAsync(db, "CASE");
        var today = Now.UtcDateTime;
        await OrderAsync(db, phone, OrderStatus.Paid, today.AddHours(-2), 100, 1, paidUtc: today.AddHours(-1));
        // 2,000 AMD at 400 per EUR = 5 EUR, paid three days ago.
        await OrderAsync(db, case_, OrderStatus.Completed, today.AddDays(-3), 1000, 2, "AMD", 400, today.AddDays(-3));
        await OrderAsync(db, case_, OrderStatus.Completed, today.AddDays(-45), 30, 1, paidUtc: today.AddDays(-45));
        await OrderAsync(db, phone, OrderStatus.Pending, today, 999, 1);
        await OrderAsync(db, phone, OrderStatus.Completed, today.AddDays(-80), 70, 1, paidUtc: today.AddDays(-80));
        db.Refunds.Add(new Refund { OrderId = (await OrderAsync(db, case_, OrderStatus.Completed, today.AddDays(-5), 20, 1, paidUtc: today.AddDays(-5))).Id, Amount = 20, Method = "manual" });
        await db.SaveChangesAsync();

        var sales = (await Dashboard(db).GetAsync(All)).Sales!;

        Assert.Equal(("EUR", 100m, 1), (sales.Currency, sales.Today, sales.TodayOrders));
        Assert.Equal((125m, 3, 30m, 41.67m, 20m), (sales.Last30, sales.Last30Orders, sales.Previous30, sales.AverageOrder, sales.Refunds30));
        Assert.Equal(DashboardService.ChartDays, sales.Days.Count);
        Assert.Equal((new DateOnly(2026, 11, 16), new DateOnly(2026, 12, 15)), (sales.Days[0].Date, sales.Days[^1].Date));
        Assert.Equal(new DashboardDay(new DateOnly(2026, 12, 12), 5, 1), sales.Days[^4]);
        Assert.Equal([("Phone X", 1, 100m), ("Phone X", 3, 25m)], sales.TopProducts.Select(t => (t.Name, t.Quantity, t.Revenue)));
        Assert.Equal(phone.PublicNumber, sales.TopProducts[0].ProductNumber);
    }

    [Fact]
    public void Summarize_fills_empty_days_and_keeps_the_newest_name()
    {
        var today = new DateOnly(2026, 12, 15);
        var id = Guid.NewGuid();
        var sales = DashboardService.Summarize("EUR", today, [], [
            (id, 7, "Old name", 1, 10m, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)),
            (id, 7, "New name", 2, 20m, new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc)),
        ], 0);

        Assert.All(sales.Days, d => Assert.Equal((0m, 0), (d.Sales, d.Orders)));
        Assert.Equal((0m, 0m), (sales.Today, sales.AverageOrder));
        Assert.Equal(new TopProduct(id, 7, "New name", 3, 30), Assert.Single(sales.TopProducts));
    }

    [Fact]
    public async Task Orders_returns_stock_and_reviews_show_what_waits()
    {
        await using var db = _database.CreateContext();
        var phone = await TestData.SaveProductAsync(db, "PHONE");
        phone.IsPublished = true;
        var empty = await TestData.SaveProductAsync(db, "EMPTY");
        empty.IsPublished = true;
        phone.Stock = 3;
        db.StockItems.Add(new StockItemInfo { ItemId = phone.Id, ProductId = phone.Id, MinimumStock = 5 });
        foreach (var id in new[] { "c-1", "c-2" })
            db.Users.Add(new AppUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant() });
        db.ProductReviews.Add(new ProductReview { ProductId = phone.Id, CustomerId = "c-1", Body = "Nice", Locale = "en", Rating = 5, Status = ReviewStatus.Pending });
        db.ProductReviews.Add(new ProductReview { ProductId = phone.Id, CustomerId = "c-2", Body = "Fine", Locale = "en", Rating = 4, Status = ReviewStatus.Approved });
        await db.SaveChangesAsync();
        var t = Now.UtcDateTime;
        await OrderAsync(db, phone, OrderStatus.Pending, t.AddMinutes(-50), 10, 1);
        await OrderAsync(db, phone, OrderStatus.Paid, t.AddMinutes(-40), 10, 1, paidUtc: t);
        await OrderAsync(db, phone, OrderStatus.Paid, t.AddMinutes(-30), 10, 1, paidUtc: t, pickup: true);
        var done = await OrderAsync(db, phone, OrderStatus.Completed, t.AddMinutes(-20), 10, 1, paidUtc: t);
        db.ReturnRequests.Add(new ReturnRequest { Number = 1, OrderId = done.Id, Reason = "Broken" });
        db.ReturnRequests.Add(new ReturnRequest { Number = 2, OrderId = done.Id, Reason = "Wrong", Status = ReturnStatus.Approved });
        await db.SaveChangesAsync();

        var view = await Dashboard(db).GetAsync(All);

        var orders = view.Orders!;
        Assert.Equal((1, 1, 1, 1, 1), (orders.AwaitingPayment, orders.ToShip, orders.ReadyForPickup, orders.ReturnsRequested, orders.ReturnsToReceive));
        Assert.Equal([1004L, 1003, 1002, 1001], orders.Recent.Select(o => o.Number));
        Assert.Equal(new DashboardStock(1, 1), view.Stock);
        Assert.Equal(1, view.ReviewsPending);
    }

    [Fact]
    public async Task Parts_without_permission_stay_empty()
    {
        await using var db = _database.CreateContext();

        var warehouse = await Dashboard(db).GetAsync(new HashSet<string> { Permissions.InventoryView, Permissions.OrdersView });

        Assert.Null(warehouse.Sales);
        Assert.Null(warehouse.ReviewsPending);
        Assert.NotNull(warehouse.Orders);
        Assert.Equal(new DashboardStock(0, 0), warehouse.Stock);
        Assert.Contains(Permissions.ReportsView, DashboardService.Parts);
    }
}
