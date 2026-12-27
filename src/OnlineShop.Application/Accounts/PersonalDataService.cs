using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Customers;

namespace OnlineShop.Application.Accounts;

/// <summary>
/// The customer's data rights: download everything stored about them, and delete the account.
/// Deleting erases personal data but keeps orders (financial records) attached to an anonymous account row.
/// </summary>
public sealed class PersonalDataService(
    IAccountIdentity identity,
    IAccountDataIdentity data,
    IApplicationDbContext db,
    AddressService addresses,
    Search.SearchEngineRefresh engineRefresh,
    TimeProvider clock,
    IOptions<AuthOptions> auth)
{
    /// <summary>Everything the shop holds about the customer, for the GDPR download (every personal table must be here).</summary>
    public async Task<Result<PersonalDataExport>> ExportAsync(string userId, CancellationToken cancellationToken = default)
    {
        var account = await data.GetAccountDataAsync(userId);
        if (account is null)
            return AppError.NotFound(AccountErrors.NotFound, "Account not found.");

        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.CustomerId == userId)
            .OrderBy(o => o.OrderedUtc)
            .Select(o => new
            {
                o.Number, o.OrderedUtc, o.Status, o.Subtotal, o.Discount, o.Tax, o.Shipping, o.Total, o.Currency,
                Contact = new OrderContactData(o.Email, o.RecipientName, o.PhoneNumber, o.CountryCode, o.Region, o.City, o.Line1, o.Line2, o.PostalCode, o.Note),
                Items = o.Items.Select(i => new OrderItemData(i.ProductName, i.UnitPrice, i.Quantity)).ToList()
            })
            .ToListAsync(cancellationToken);
        var payments = (await db.Payments.AsNoTracking()
                .Join(db.Orders.Where(o => o.CustomerId == userId), p => p.OrderId, o => o.Id, (p, o) => new
                {
                    o.Number, p.StartedUtc, Data = new OrderPaymentData(p.StartedUtc, p.Gateway, p.Amount, p.Currency, p.Status.ToString(), p.TransactionId, p.CardMask),
                })
                .ToListAsync(cancellationToken))
            .OrderBy(p => p.StartedUtc).ToLookup(p => p.Number, p => p.Data);

        var cart = await db.CartItems.AsNoTracking()
            .Where(i => i.Cart.CustomerId == userId)
            .Select(i => new CartItemData(i.Product.Name, i.Quantity))
            .ToListAsync(cancellationToken);

        var compare = await db.CompareItems.AsNoTracking()
            .Where(c => c.CustomerId == userId)
            .OrderBy(c => c.SortOrder)
            .Join(db.Products.IgnoreQueryFilters(), c => c.ProductId, p => p.Id, (c, p) => new SavedProductData(p.PublicNumber, p.Name, c.AddedUtc))
            .ToListAsync(cancellationToken);

        var wishlist = await db.WishlistItems.AsNoTracking()
            .Where(w => w.CustomerId == userId)
            .OrderBy(w => w.AddedUtc)
            .Join(db.Products.IgnoreQueryFilters(), w => w.ProductId, p => p.Id, (w, p) => new SavedProductData(p.PublicNumber, p.Name, w.AddedUtc))
            .ToListAsync(cancellationToken);

        var reviews = await db.ProductReviews.AsNoTracking().IgnoreQueryFilters()
            .Where(r => r.CustomerId == userId)
            .OrderBy(r => r.CreatedUtc)
            .Join(db.Products.IgnoreQueryFilters(), r => r.ProductId, p => p.Id,
                (r, p) => new ReviewData(p.PublicNumber, p.Name, r.Rating, r.Title, r.Body, r.Status.ToString(), r.CreatedUtc))
            .ToListAsync(cancellationToken);

        var devices = (await db.PushSubscriptions.AsNoTracking().Where(s => s.CustomerId == userId).OrderBy(s => s.CreatedUtc)
                .Select(s => new { s.Endpoint, s.Locale, s.CreatedUtc }).ToListAsync(cancellationToken))
            .Select(s => new NotificationDeviceData(new Uri(s.Endpoint).Host, s.Locale, s.CreatedUtc)).ToList();

        var address = Messaging.NewsletterService.Normalize(account.Email);
        var newsletter = address is null ? null : await db.NewsletterSubscribers.AsNoTracking().Where(s => s.Email == address)
            .Select(s => new NewsletterData(s.Email, s.Status.ToString(), s.CreatedUtc, s.ConfirmedUtc, s.UnsubscribedUtc)).FirstOrDefaultAsync(cancellationToken);
        var alerts = await db.WishlistAlerts.AsNoTracking().AnyAsync(a => a.CustomerId == userId, cancellationToken);
        var contact = await db.ContactMessages.AsNoTracking().Where(m => m.CustomerId == userId || (address != null && m.Email == address))
            .OrderBy(m => m.Number)
            .Select(m => new ContactMessageData(m.Number, m.CreatedUtc, m.Subject, m.Body, m.Replies.OrderBy(r => r.CreatedUtc).Select(r => r.Body).ToList()))
            .ToListAsync(cancellationToken);
        // Ordered before the projection: a record's constructor arguments cannot be sorted on in SQL.
        var conversations = await (
                from e in db.OrderEvents.AsNoTracking()
                join o in db.Orders.Where(o => o.CustomerId == userId) on e.OrderId equals o.Id
                where (e.Kind == Domain.Sales.OrderEventKind.CustomerMessage || e.Kind == Domain.Sales.OrderEventKind.StaffMessage) && e.Text != null
                orderby e.CreatedUtc
                select new OrderConversationData(o.Number, e.CreatedUtc, e.Kind == Domain.Sales.OrderEventKind.StaffMessage, e.Text!))
            .ToListAsync(cancellationToken);

        var asked = await db.AssistantConversations.AsNoTracking().Where(c => c.CustomerId == userId).OrderBy(c => c.CreatedUtc)
            .Select(c => new { c.Id, c.CreatedUtc }).ToListAsync(cancellationToken);
        var askedIds = asked.Select(c => c.Id).ToList();
        var assistantMessages = (await db.AssistantMessages.AsNoTracking().Where(m => askedIds.Contains(m.ConversationId)).OrderBy(m => m.Number)
                .Select(m => new { m.ConversationId, Data = new AssistantMessageData(m.CreatedUtc, !m.FromCustomer, m.Body, m.Helpful) }).ToListAsync(cancellationToken))
            .ToLookup(m => m.ConversationId, m => m.Data);

        return new PersonalDataExport(
            clock.GetUtcNow().UtcDateTime,
            account,
            await addresses.ListAsync(userId, cancellationToken),
            orders.Select(o => new OrderData(o.Number, o.OrderedUtc, o.Status.ToString(), o.Subtotal, o.Discount, o.Tax, o.Shipping, o.Total, o.Currency, o.Contact, o.Items, payments[o.Number].ToList())).ToList(),
            cart,
            compare,
            wishlist,
            reviews,
            devices,
            newsletter,
            alerts,
            contact,
            conversations,
            asked.Select(c => new AssistantData(c.CreatedUtc, assistantMessages[c.Id].ToList())).ToList());
    }

    /// <param name="signedInAt">When this session's sign-in happened (<see cref="AccountClaims.AuthTime"/>), if known.</param>
    public async Task<Result<bool>> DeleteAsync(string userId, DeleteAccountRequest request, DateTimeOffset? signedInAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await identity.FindAsync(userId);
        if (user is null)
            return AppError.NotFound(AccountErrors.NotFound, "Account not found.");

        // Staff accounts are removed by an administrator (staff management), so a shop never loses its last admin.
        if (user.IsStaff)
            return AppError.Forbidden(ProfileErrors.StaffCannotDelete, "Staff accounts cannot delete themselves.");

        var confirmed = await identity.HasPasswordAsync(userId)
            ? !string.IsNullOrEmpty(request.Password) && await data.CheckPasswordAsync(userId, request.Password)
            : signedInAt is { } at && clock.GetUtcNow() - at <= TimeSpan.FromMinutes(auth.Value.ReauthenticationMinutes);
        if (!confirmed)
            return await identity.HasPasswordAsync(userId)
                ? AppError.Validation(ProfileErrors.PasswordIncorrect, "The password is not correct.")
                : AppError.Forbidden(ProfileErrors.ReauthenticationRequired, "Sign in again, then delete the account.");

        // Real deletes (not soft deletes): the point is that the data is gone. Each step is idempotent, and the
        // account row is erased last, so a failure half-way can simply be retried by the still signed-in user.
        await db.CustomerAddresses.IgnoreQueryFilters().Where(a => a.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        // By cart id, not through the navigation: a join becomes a subquery on cart_items itself, which MySQL refuses.
        var carts = db.Carts.IgnoreQueryFilters().Where(c => c.CustomerId == userId).Select(c => c.Id);
        await db.CartItems.IgnoreQueryFilters().Where(i => carts.Contains(i.CartId)).ExecuteDeleteAsync(cancellationToken);
        await db.Carts.IgnoreQueryFilters().Where(c => c.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.CompareItems.Where(c => c.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.WishlistItems.Where(w => w.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.PushSubscriptions.Where(s => s.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.WishlistAlerts.Where(a => a.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        // The newsletter address and contact messages belong to the account's email too (also those sent signed out).
        var address = Messaging.NewsletterService.Normalize(user.Email);
        if (address is not null)
            await db.NewsletterSubscribers.IgnoreQueryFilters().Where(s => s.Email == address).ExecuteDeleteAsync(cancellationToken);
        await db.ContactReplies.IgnoreQueryFilters()
            .Where(r => db.ContactMessages.IgnoreQueryFilters().Any(m => m.Id == r.MessageId && (m.CustomerId == userId || (address != null && m.Email == address))))
            .ExecuteDeleteAsync(cancellationToken);
        await db.ContactMessages.IgnoreQueryFilters().Where(m => m.CustomerId == userId || (address != null && m.Email == address)).ExecuteDeleteAsync(cancellationToken);
        await Assistant.AssistantMaintenanceService.EraseAsync(
            db, await db.AssistantConversations.IgnoreQueryFilters().Where(c => c.CustomerId == userId).Select(c => c.Id).ToListAsync(cancellationToken), cancellationToken);
        // Reviews are the customer's own words: erased, and the products' ratings recomputed without them.
        var reviewed = await db.ProductReviews.IgnoreQueryFilters().Where(r => r.CustomerId == userId).Select(r => r.ProductId).ToListAsync(cancellationToken);
        await db.ProductReviews.IgnoreQueryFilters().Where(r => r.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        foreach (var productId in reviewed.Distinct())
            await Catalog.Reviews.ReviewService.UpdateRatingAsync(db, engineRefresh, productId, cancellationToken);
        await db.PhoneVerificationCodes
            .Where(c => c.UserId == userId || (user.PhoneNumber != null && c.PhoneNumber == user.PhoneNumber))
            .ExecuteDeleteAsync(cancellationToken);
        // Orders stay (financial records with product snapshots and totals), without who they went to and where.
        await db.Orders.IgnoreQueryFilters().Where(o => o.CustomerId == userId).ExecuteUpdateAsync(s => s
            .SetProperty(o => o.Email, (string?)null)
            .SetProperty(o => o.RecipientName, "")
            .SetProperty(o => o.PhoneNumber, "")
            .SetProperty(o => o.Region, (string?)null)
            .SetProperty(o => o.City, (string?)null)
            .SetProperty(o => o.Line1, (string?)null)
            .SetProperty(o => o.Line2, (string?)null)
            .SetProperty(o => o.PostalCode, (string?)null)
            .SetProperty(o => o.Note, (string?)null), cancellationToken);
        // Messages on the kept orders are the customer's words (and the shop's answers to them).
        await db.OrderEvents.Where(e => (e.Kind == Domain.Sales.OrderEventKind.CustomerMessage || e.Kind == Domain.Sales.OrderEventKind.StaffMessage)
                && db.Orders.IgnoreQueryFilters().Any(o => o.Id == e.OrderId && o.CustomerId == userId))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Text, (string?)null), cancellationToken);
        await db.Payments.Where(p => db.Orders.IgnoreQueryFilters().Any(o => o.Id == p.OrderId && o.CustomerId == userId))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CardMask, (string?)null), cancellationToken);

        await data.EraseAsync(userId);
        return true;
    }
}
