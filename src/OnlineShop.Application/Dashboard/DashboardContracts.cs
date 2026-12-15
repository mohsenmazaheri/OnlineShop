using OnlineShop.Domain.Sales;

namespace OnlineShop.Application.Dashboard;

/// <summary>One day of the sales chart (UTC day, like the books): invoiced amount in the base currency and invoice count.</summary>
public sealed record DashboardDay(DateOnly Date, decimal Sales, int Orders);

/// <summary>A best seller of the last 30 days by invoiced revenue (base currency).</summary>
public sealed record TopProduct(Guid ProductId, long ProductNumber, string Name, int Quantity, decimal Revenue);

/// <summary>
/// Sales (reports.view): invoiced order totals (with shipping and tax) in the base currency for today, the last 30 days
/// and the 30 before, refunds of the last 30 days, the daily chart and the best sellers.
/// </summary>
public sealed record DashboardSales(
    string Currency,
    decimal Today,
    int TodayOrders,
    decimal Last30,
    int Last30Orders,
    decimal Previous30,
    decimal AverageOrder,
    decimal Refunds30,
    IReadOnlyList<DashboardDay> Days,
    IReadOnlyList<TopProduct> TopProducts);

/// <summary>A recent order (in its own currency; a shop-defined symbol such as "تومان" when it has one).</summary>
public sealed record RecentOrder(long Number, DateTime OrderedUtc, string RecipientName, OrderStatus Status, decimal Total, string Currency, string? CurrencySymbol);

/// <summary>Orders (orders.view): what waits for someone, and the newest orders.</summary>
public sealed record DashboardOrders(
    int AwaitingPayment,
    int ToShip,
    int ReadyForPickup,
    int ReturnsRequested,
    int ReturnsToReceive,
    IReadOnlyList<RecentOrder> Recent);

/// <summary>Stock (inventory.view): items at or below their minimum, and published items with nothing in stock.</summary>
public sealed record DashboardStock(int LowStock, int OutOfStock);

/// <summary>The admin start page; each part is null when the staff member lacks its permission.</summary>
public sealed record DashboardView(DashboardSales? Sales, DashboardOrders? Orders, DashboardStock? Stock, int? ReviewsPending);
