using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Staff;
using OnlineShop.Domain.Sales;

namespace OnlineShop.Application.Customers;

/// <summary>Customer accounts' error codes (web: admin.customerErrors).</summary>
public static class CustomerErrors
{
    public const string NotFound = "customer.not_found";
    public const string AlreadySuspended = "customer.already_suspended";
    public const string NotSuspended = "customer.not_suspended";
}

/// <summary>A customer account as the back office sees it (never a staff account: those are on the staff page).</summary>
public sealed record CustomerAccount(
    string UserId,
    string? DisplayName,
    string? Email,
    bool EmailConfirmed,
    string? PhoneNumber,
    bool PhoneNumberConfirmed,
    DateTime CreatedUtc,
    bool Suspended);

/// <summary>Customer accounts in the identity store (implemented with ASP.NET Core Identity in Infrastructure).</summary>
public interface ICustomerDirectory
{
    /// <summary>
    /// Accounts without a staff role, not erased, the newest first; <paramref name="query"/> matches part of the name,
    /// email or phone number (digits, with or without the leading 0 or country code).
    /// </summary>
    Task<(IReadOnlyList<CustomerAccount> Items, int Total)> SearchAsync(string? query, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The customer account, or null for unknown, erased and staff accounts.</summary>
    Task<CustomerAccount?> FindAsync(string userId, CancellationToken cancellationToken = default);
}

public sealed record CustomerListItem(string Id, string? Name, string? Email, string? PhoneNumber, DateTime CreatedUtc, bool Suspended, int Orders);

public sealed record CustomerListPage(IReadOnlyList<CustomerListItem> Items, int Page, int PageSize, int Total);

public sealed record CustomerOrderSummary(long Number, OrderStatus Status, decimal Total, string Currency, string? CurrencySymbol, DateTime CreatedUtc);

public sealed record CustomerDetails(
    string Id,
    string? Name,
    string? Email,
    bool EmailConfirmed,
    string? PhoneNumber,
    bool PhoneNumberConfirmed,
    DateTime CreatedUtc,
    bool Suspended,
    int OrderCount,
    IReadOnlyList<CustomerOrderSummary> Orders,
    IReadOnlyList<AddressView> Addresses);

/// <summary>
/// The back office's customers: find an account by name, email or phone, see its orders and addresses, and suspend it
/// (no sign-in by any method, open sessions end at the next check) or let it in again. Staff accounts are not
/// customers here; they are managed on the staff page. Changes are in the audit log (the users row).
/// </summary>
public sealed class CustomerAdminService(IApplicationDbContext db, ICustomerDirectory directory, IStaffIdentity identity, AddressService addresses)
{
    public const int PageSize = 30;

    /// <summary>The newest orders shown with a customer.</summary>
    public const int OrdersShown = 50;

    /// <summary>One page of customer accounts (no staff, no erased ones) by name, email or phone, with their order counts.</summary>
    public async Task<CustomerListPage> ListAsync(string? query, int page, CancellationToken cancellationToken = default)
    {
        page = Math.Clamp(page, 1, 10_000);
        var (items, total) = await directory.SearchAsync(Clean(query), page, PageSize, cancellationToken);
        var ids = items.Select(i => i.UserId).ToList();
        var counts = await db.Orders.AsNoTracking()
            .Where(o => o.CustomerId != null && ids.Contains(o.CustomerId))
            .GroupBy(o => o.CustomerId!)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Id, g => g.Count, cancellationToken);
        return new CustomerListPage(
            items.Select(c => new CustomerListItem(c.UserId, c.DisplayName, c.Email, c.PhoneNumber, c.CreatedUtc, c.Suspended, counts.GetValueOrDefault(c.UserId))).ToList(),
            page, PageSize, total);
    }

    /// <summary>A customer's account details and latest orders; staff accounts answer not found.</summary>
    public async Task<Result<CustomerDetails>> GetAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (await directory.FindAsync(userId, cancellationToken) is not { } customer)
            return NotFound();
        var orders = db.Orders.AsNoTracking().Where(o => o.CustomerId == userId);
        var count = await orders.CountAsync(cancellationToken);
        var recent = await orders.OrderByDescending(o => o.Number).Take(OrdersShown)
            .Select(o => new { o.Number, o.Status, o.Total, o.Currency, o.CreatedUtc })
            .ToListAsync(cancellationToken);
        var symbols = await OrderQueries.SymbolsAsync(db, cancellationToken);
        return new CustomerDetails(
            customer.UserId, customer.DisplayName, customer.Email, customer.EmailConfirmed, customer.PhoneNumber, customer.PhoneNumberConfirmed,
            customer.CreatedUtc, customer.Suspended, count,
            recent.Select(o => new CustomerOrderSummary(o.Number, o.Status, o.Total, o.Currency, symbols.GetValueOrDefault(o.Currency), o.CreatedUtc)).ToList(),
            await addresses.ListAsync(userId, cancellationToken));
    }

    public async Task<Result<bool>> SuspendAsync(string userId, CancellationToken cancellationToken = default) =>
        await SetSuspendedAsync(userId, true, cancellationToken);

    public async Task<Result<bool>> ReactivateAsync(string userId, CancellationToken cancellationToken = default) =>
        await SetSuspendedAsync(userId, false, cancellationToken);

    private async Task<Result<bool>> SetSuspendedAsync(string userId, bool suspended, CancellationToken cancellationToken)
    {
        if (await directory.FindAsync(userId, cancellationToken) is not { } customer)
            return NotFound();
        if (customer.Suspended == suspended)
            return suspended
                ? AppError.Conflict(CustomerErrors.AlreadySuspended, "The account is already suspended.")
                : AppError.Conflict(CustomerErrors.NotSuspended, "The account is not suspended.");
        await identity.SetSuspendedAsync(userId, suspended);
        return true;
    }

    private static string? Clean(string? query) => string.IsNullOrWhiteSpace(query) ? null : query.Trim()[..Math.Min(query.Trim().Length, 100)];

    private static AppError NotFound() => AppError.NotFound(CustomerErrors.NotFound, "No such customer.");
}
