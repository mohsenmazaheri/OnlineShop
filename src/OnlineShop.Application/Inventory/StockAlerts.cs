using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Inventory;

/// <summary>Stock warnings shared by the stock list and the admin dashboard.</summary>
public static class StockAlerts
{
    /// <summary>How many items (products without variants, and variants) are at or below their minimum stock.</summary>
    public static async Task<int> LowStockCountAsync(IApplicationDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return await db.Products.CountAsync(p => !p.Variants.Any() && db.StockItems.Any(i => i.ItemId == p.Id && i.MinimumStock != null && p.Stock <= i.MinimumStock), cancellationToken)
            + await db.ProductVariants.CountAsync(v => !v.Product.IsDeleted && db.StockItems.Any(i => i.ItemId == v.Id && i.MinimumStock != null && v.Stock <= i.MinimumStock), cancellationToken);
    }
}
