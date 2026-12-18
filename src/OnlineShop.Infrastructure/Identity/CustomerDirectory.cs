using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Customers;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.Infrastructure.Identity;

/// <summary><see cref="ICustomerDirectory"/> over the Identity tables: every account without a staff role.</summary>
public sealed class CustomerDirectory(AppDbContext db) : ICustomerDirectory
{
    public async Task<(IReadOnlyList<CustomerAccount> Items, int Total)> SearchAsync(string? query, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var customers = Customers();
        if (query is not null)
        {
            var upper = query.ToUpperInvariant();
            // A phone is stored as +989121234567: "0912 123", "912123" and "+98 912" all find it.
            var digits = new string(query.Where(char.IsAsciiDigit).ToArray()).TrimStart('0');
            customers = digits.Length >= 3
                ? customers.Where(u => (u.NormalizedEmail != null && u.NormalizedEmail.Contains(upper))
                    || (u.DisplayName != null && u.DisplayName.Contains(query))
                    || (u.PhoneNumber != null && u.PhoneNumber.Contains(digits)))
                : customers.Where(u => (u.NormalizedEmail != null && u.NormalizedEmail.Contains(upper))
                    || (u.DisplayName != null && u.DisplayName.Contains(query)));
        }

        var total = await customers.CountAsync(cancellationToken);
        var users = await customers.OrderByDescending(u => u.CreatedUtc).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        return (users.Select(ToAccount).ToList(), total);
    }

    public async Task<CustomerAccount?> FindAsync(string userId, CancellationToken cancellationToken = default) =>
        await Customers().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken) is { } user ? ToAccount(user) : null;

    /// <summary>Not erased, and no staff role.</summary>
    private IQueryable<AppUser> Customers()
    {
        var staffRoles = AppRoles.Staff.ToList();
        var staffRoleIds = db.Roles.Where(r => staffRoles.Contains(r.Name!)).Select(r => r.Id);
        return db.Users.AsNoTracking()
            .Where(u => u.ErasedUtc == null && !db.UserRoles.Any(ur => ur.UserId == u.Id && staffRoleIds.Contains(ur.RoleId)));
    }

    private static CustomerAccount ToAccount(AppUser user) =>
        new(user.Id, user.DisplayName, user.Email, user.EmailConfirmed, user.PhoneNumber, user.PhoneNumberConfirmed, user.CreatedUtc, user.SuspendedUtc is not null);
}
