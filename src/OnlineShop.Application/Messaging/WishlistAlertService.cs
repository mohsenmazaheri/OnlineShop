using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Common;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Customers;

namespace OnlineShop.Application.Messaging;

/// <summary>Whether the customer gets wishlist alerts, and whether they can (a confirmed email is needed).</summary>
public sealed record WishlistAlertView(bool On, bool EmailConfirmed);

public sealed record WishlistAlertRequest(bool On, string? Locale = null);

public sealed record AlertTokenRequest(string Token);

/// <summary>
/// "Back in stock" and "cheaper" emails (and push) for wishlist products, for customers who switched them on. Each
/// wishlist item remembers what the customer last saw (<see cref="WishlistItem.SeenInStock"/>, <see cref="WishlistItem.SeenPrice"/>);
/// a run tells about products that became buyable, or are buyable below the price last told, in one message per
/// customer and at most one a day (what waits is told the next day).
/// </summary>
public sealed partial class WishlistAlertService(
    IApplicationDbContext db,
    IProductQueries products,
    IAccountIdentity identity,
    IEmailSender email,
    PushSubscriptionService push,
    ISignedTokens tokens,
    IStoreSettings settings,
    IOptions<StoreOptions> store,
    TimeProvider clock,
    ILogger<WishlistAlertService> logger)
{
    public const string EmailUnconfirmedCode = "account.alerts_email_unconfirmed";
    public const string LinkInvalidCode = "account.alerts_link_invalid";
    public const string UnsubscribePurpose = "alerts-unsubscribe";

    /// <summary>The shortest time between two alerts to one customer.</summary>
    public static readonly TimeSpan MinimumGap = TimeSpan.FromHours(20);

    /// <summary>Customers handled per run (the worker runs again soon).</summary>
    public const int BatchSize = 200;

    private StoreOptions Store => store.Value;

    /// <summary>Whether the customer gets wishlist alerts, and whether they could (a confirmed email is needed).</summary>
    public async Task<WishlistAlertView> GetAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await identity.FindAsync(userId);
        var on = await db.WishlistAlerts.AsNoTracking().AnyAsync(a => a.CustomerId == userId, cancellationToken);
        return new WishlistAlertView(on, user is { EmailConfirmed: true, Email: not null });
    }

    /// <summary>Turns the alerts on (only with a confirmed email) or off.</summary>
    public async Task<Result<WishlistAlertView>> SetAsync(string userId, WishlistAlertRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await identity.FindAsync(userId);
        if (request.On)
        {
            if (user is not { EmailConfirmed: true, Email: not null })
                return AppError.Validation(EmailUnconfirmedCode, "Confirm the account's email address first.");
            var alert = await db.WishlistAlerts.FirstOrDefaultAsync(a => a.CustomerId == userId, cancellationToken);
            if (alert is null)
            {
                db.WishlistAlerts.Add(new WishlistAlert { CustomerId = userId, CreatedUtc = clock.GetUtcNow().UtcDateTime, Locale = Store.ContentLocale(request.Locale ?? user.PreferredLocale) });
                await db.SaveChangesAsync(cancellationToken);
                // From now on: what is on the list already is "seen" as it is today.
                await SnapshotAsync(userId, cancellationToken);
            }
            else if (request.Locale is not null)
            {
                alert.Locale = Store.ContentLocale(request.Locale);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            await db.WishlistAlerts.Where(a => a.CustomerId == userId).ExecuteDeleteAsync(cancellationToken);
        }
        return await GetAsync(userId, cancellationToken);
    }

    /// <summary>The "stop these emails" link and its one-click POST: works without signing in.</summary>
    public async Task<Result<bool>> UnsubscribeAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (tokens.Read(UnsubscribePurpose, token) is not { Length: > 0 } customerId)
            return AppError.Validation(LinkInvalidCode, "The link is not valid.");
        await db.WishlistAlerts.Where(a => a.CustomerId == customerId).ExecuteDeleteAsync(cancellationToken);
        return true;
    }

    /// <summary>Sends what is due; returns how many customers were told.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        // Note every sell-out at once (not only when telling): a product that runs out and comes back between two
        // emails is then "back in stock", not merely cheaper or no news at all.
        await db.WishlistItems
            .Where(w => w.SeenInStock && db.WishlistAlerts.Any(a => a.CustomerId == w.CustomerId)
                && !db.Products.Any(p => p.Id == w.ProductId && p.IsPublished && p.Stock - p.Reserved > 0))
            .ExecuteUpdateAsync(s => s.SetProperty(w => w.SeenInStock, false), cancellationToken);
        var due = await db.WishlistAlerts.AsNoTracking()
            .Where(a => a.LastSentUtc == null || a.LastSentUtc <= now - MinimumGap)
            .Where(a => db.WishlistItems.Any(w => w.CustomerId == a.CustomerId
                && db.Products.Any(p => p.Id == w.ProductId && p.IsPublished && p.Stock - p.Reserved > 0
                    && (!w.SeenInStock || w.SeenPrice == null || p.Price < w.SeenPrice))))
            .OrderBy(a => a.LastSentUtc).Take(BatchSize)
            .Select(a => new { a.CustomerId, a.Locale })
            .ToListAsync(cancellationToken);

        var told = 0;
        foreach (var alert in due)
        {
            if (await TellAsync(alert.CustomerId, alert.Locale, now, cancellationToken))
                told++;
        }
        return told;
    }

    private async Task<bool> TellAsync(string customerId, string locale, DateTime now, CancellationToken cancellationToken)
    {
        var items = await db.WishlistItems.Where(w => w.CustomerId == customerId).ToListAsync(cancellationToken);
        var live = await db.Products.AsNoTracking().Where(p => items.Select(i => i.ProductId).Contains(p.Id) && p.IsPublished)
            .Select(p => new { p.Id, p.Price, InStock = p.Stock - p.Reserved > 0 }).ToDictionaryAsync(p => p.Id, cancellationToken);

        var news = new List<(Guid Id, bool BackInStock, decimal? Was)>();
        foreach (var item in items)
        {
            if (!live.TryGetValue(item.ProductId, out var product))
                continue;
            if (product.InStock && item.SeenPrice is { } seen && (!item.SeenInStock || product.Price < seen))
                news.Add((item.ProductId, !item.SeenInStock, product.Price < seen ? seen : null));
            item.SeenInStock = product.InStock;
            // The price is "seen" when it is told (or the first time); a rise and a fall back are not news.
            if (item.SeenPrice is null || (product.InStock && product.Price < item.SeenPrice))
                item.SeenPrice = product.Price;
        }

        var sent = false;
        var user = await identity.FindAsync(customerId);
        if (news.Count > 0 && user is { EmailConfirmed: true, Email: { } address })
        {
            var lines = await LinesAsync(news, locale, cancellationToken);
            if (lines.Count > 0)
            {
                var root = Store.PublicUrl.TrimEnd('/');
                var token = Uri.EscapeDataString(tokens.Create(UnsubscribePurpose, customerId));
                try
                {
                    await email.SendAsync(CustomerEmails.WishlistAlert(locale, address, settings.Name, lines,
                        new Uri($"{root}/{locale}/account/wishlist"),
                        new Uri($"{root}/{locale}/unsubscribe?list=alerts&token={token}"),
                        new Uri($"{root}/api/v1/alerts/unsubscribe?token={token}")), cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Not marked as seen: the next run tries again.
                    LogSendFailed(logger, ex);
                    db.ChangeTracker.Clear();
                    return false;
                }
                sent = true;
                await push.NotifyAsync(customerId, browserLocale =>
                {
                    var (title, body) = CustomerEmails.WishlistAlertPush(browserLocale, settings.Name, lines);
                    return new PushMessage(title, body, $"/{browserLocale}/account/wishlist");
                }, cancellationToken);
            }
        }

        if (sent)
            await db.WishlistAlerts.Where(a => a.CustomerId == customerId).ExecuteUpdateAsync(s => s.SetProperty(a => a.LastSentUtc, now), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return sent;
    }

    private async Task<List<AlertLine>> LinesAsync(List<(Guid Id, bool BackInStock, decimal? Was)> news, string locale, CancellationToken cancellationToken)
    {
        var cards = await products.CardsAsync(news.Select(n => n.Id).ToList(), locale, cancellationToken);
        var ids = await db.Products.AsNoTracking().Where(p => news.Select(n => n.Id).Contains(p.Id)).Select(p => new { p.Id, p.PublicNumber }).ToDictionaryAsync(p => p.PublicNumber, p => p.Id, cancellationToken);
        var currency = Store.Currency;
        var symbol = (await OrderQueries.SymbolsAsync(db, cancellationToken)).GetValueOrDefault(currency);
        string money(decimal amount) => OrderNotifier.FormatTotal(amount, currency, locale, symbol);
        var root = Store.PublicUrl.TrimEnd('/');
        return cards.Where(c => ids.ContainsKey(c.Number)).Select(card =>
        {
            var info = news.First(n => n.Id == ids[card.Number]);
            return new AlertLine(card.Name, new Uri($"{root}/{locale}/p/{card.Number}/{Uri.EscapeDataString(card.Slug)}"), money(card.Price),
                info.Was is { } was ? money(was) : null, info.BackInStock);
        }).ToList();
    }

    /// <summary>Marks the customer's wishlist as seen as it is now (when alerts are switched on).</summary>
    private async Task SnapshotAsync(string customerId, CancellationToken cancellationToken)
    {
        var items = await db.WishlistItems.Where(w => w.CustomerId == customerId).ToListAsync(cancellationToken);
        var live = await db.Products.AsNoTracking().Where(p => items.Select(i => i.ProductId).Contains(p.Id))
            .Select(p => new { p.Id, p.Price, InStock = p.Stock - p.Reserved > 0 }).ToDictionaryAsync(p => p.Id, cancellationToken);
        foreach (var item in items)
        {
            if (live.TryGetValue(item.ProductId, out var product))
                (item.SeenPrice, item.SeenInStock) = (product.Price, product.InStock);
        }
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A wishlist alert email could not be sent.")]
    private static partial void LogSendFailed(ILogger logger, Exception exception);
}
