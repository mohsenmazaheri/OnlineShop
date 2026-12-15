using OnlineShop.Application.Inventory;
using OnlineShop.Domain.Inventory;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class StockAlertsTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Counts_items_at_or_below_their_minimum_only()
    {
        await using var db = _database.CreateContext();
        var low = await TestData.SaveProductAsync(db, "LOW");
        var fine = await TestData.SaveProductAsync(db, "FINE");
        var free = await TestData.SaveProductAsync(db, "FREE");
        low.Stock = 2;
        fine.Stock = 9;
        db.StockItems.Add(new StockItemInfo { ItemId = low.Id, ProductId = low.Id, MinimumStock = 2 });
        db.StockItems.Add(new StockItemInfo { ItemId = fine.Id, ProductId = fine.Id, MinimumStock = 3 });
        db.StockItems.Add(new StockItemInfo { ItemId = free.Id, ProductId = free.Id });
        await db.SaveChangesAsync();

        Assert.Equal(1, await StockAlerts.LowStockCountAsync(db));
    }
}
