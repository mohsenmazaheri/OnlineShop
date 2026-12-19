using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Common;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Customers;

namespace OnlineShop.Application.Messaging;

public sealed record NewsletterRequest(string Email, string? Locale = null, string? Source = null);

public sealed record NewsletterTokenRequest(string Token);

/// <summary>The signed-in customer's subscription: their email, whether it is confirmed (needed to subscribe here) and the status.</summary>
public sealed record AccountNewsletterView(string? Email, bool EmailConfirmed, NewsletterStatus? Status);

public sealed record AccountNewsletterRequest(bool Subscribed, string? Locale = null);

public sealed record SubscriberView(Guid Id, string Email, string Locale, NewsletterStatus Status, string Source, DateTime CreatedUtc, DateTime? ConfirmedUtc, DateTime? UnsubscribedUtc);

public sealed record NewsletterCounts(int Pending, int Confirmed, int Unsubscribed);

public sealed record SubscriberPage(IReadOnlyList<SubscriberView> Items, int Total, int Page, int PageSize, NewsletterCounts Counts);

/// <summary>
/// The newsletter list with double opt-in: subscribing sends a signed link (7 days) and only its use adds the address,
/// so nobody can sign up someone else; every answer to a sign-up is the same, so the form tells nobody who is on the
/// list. Unsubscribing works with a signed link that never expires (one click, RFC 8058). The shop does not send
/// newsletters itself: staff export the confirmed addresses (with each one's unsubscribe link) to a mailing tool.
/// </summary>
public sealed partial class NewsletterService(
    IApplicationDbContext db,
    IEmailSender email,
    ISignedTokens tokens,
    IAccountIdentity identity,
    IStoreSettings settings,
    IOptions<StoreOptions> store,
    TimeProvider clock,
    ILogger<NewsletterService> logger)
{
    public const string EmailInvalidCode = "newsletter.email_invalid";
    public const string LinkInvalidCode = "newsletter.link_invalid";
    public const string NotFoundCode = "newsletter.not_found";
    public const string EmailUnconfirmedCode = "account.newsletter_email_unconfirmed";
    public const string ConfirmPurpose = "newsletter-confirm";
    public const string UnsubscribePurpose = "newsletter-unsubscribe";
    public const int PageSize = 50;

    /// <summary>How long a confirmation link works.</summary>
    public static readonly TimeSpan ConfirmationLifetime = TimeSpan.FromDays(7);

    /// <summary>A new confirmation email goes out at most this often per address (a form cannot flood a mailbox).</summary>
    public static readonly TimeSpan ResendAfter = TimeSpan.FromMinutes(10);

    private StoreOptions Store => store.Value;

    /// <summary>Asks to subscribe. Succeeds the same way whether the address is new, waiting or already on the list.</summary>
    public async Task<Result<bool>> SubscribeAsync(NewsletterRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Normalize(request.Email) is not { } address)
            return AppError.Validation(EmailInvalidCode, "Enter a valid email address.");

        var now = clock.GetUtcNow().UtcDateTime;
        var locale = Store.ContentLocale(request.Locale);
        var subscriber = await db.NewsletterSubscribers.FirstOrDefaultAsync(s => s.Email == address, cancellationToken);
        if (subscriber?.Status == NewsletterStatus.Confirmed || subscriber?.ConfirmationSentUtc > now - ResendAfter)
            return true;

        if (subscriber is null)
        {
            subscriber = new NewsletterSubscriber { Email = address, Source = Source(request.Source) };
            db.NewsletterSubscribers.Add(subscriber);
        }
        subscriber.Locale = locale;
        subscriber.Status = NewsletterStatus.Pending;
        subscriber.ConfirmationSentUtc = now;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The same address at the same moment (a double click): the other request sends the email.
            db.ChangeTracker.Clear();
            return true;
        }

        var token = tokens.Create(ConfirmPurpose, subscriber.Id.ToString("N"), now + ConfirmationLifetime);
        var link = new Uri($"{Store.PublicUrl.TrimEnd('/')}/{locale}/newsletter/confirm?token={Uri.EscapeDataString(token)}");
        try
        {
            await email.SendAsync(EmailTemplates.Render(EmailTemplate.NewsletterConfirmation, locale, Store.DefaultLocale, address, settings.Name, link), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendFailed(logger, ex);
        }
        return true;
    }

    /// <summary>The link from the confirmation email: the address is on the list from now on.</summary>
    public async Task<Result<bool>> ConfirmAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParseExact(tokens.Read(ConfirmPurpose, token), "N", out var id))
            return AppError.Validation(LinkInvalidCode, "The link is not valid or has expired.");
        var subscriber = await db.NewsletterSubscribers.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subscriber is null)
            return AppError.Validation(LinkInvalidCode, "The link is not valid or has expired.");
        if (subscriber.Status != NewsletterStatus.Confirmed)
        {
            subscriber.Status = NewsletterStatus.Confirmed;
            subscriber.ConfirmedUtc = clock.GetUtcNow().UtcDateTime;
            subscriber.UnsubscribedUtc = null;
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }

    /// <summary>The unsubscribe link of a newsletter (also the one-click POST). A deleted address counts as unsubscribed.</summary>
    public async Task<Result<bool>> UnsubscribeAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParseExact(tokens.Read(UnsubscribePurpose, token), "N", out var id))
            return AppError.Validation(LinkInvalidCode, "The link is not valid.");
        var subscriber = await db.NewsletterSubscribers.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subscriber is not null && subscriber.Status != NewsletterStatus.Unsubscribed)
        {
            subscriber.Status = NewsletterStatus.Unsubscribed;
            subscriber.UnsubscribedUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }

    /// <summary>The page a newsletter links to for leaving the list, in the subscriber's language.</summary>
    public string UnsubscribePageUrl(NewsletterSubscriber subscriber)
    {
        ArgumentNullException.ThrowIfNull(subscriber);
        return $"{Store.PublicUrl.TrimEnd('/')}/{Store.ContentLocale(subscriber.Locale)}/unsubscribe?list=newsletter&token={Uri.EscapeDataString(UnsubscribeToken(subscriber.Id))}";
    }

    /// <summary>The address a mail client POSTs to for one-click unsubscribing (header <c>List-Unsubscribe</c>).</summary>
    public string OneClickUrl(Guid subscriberId) =>
        $"{Store.PublicUrl.TrimEnd('/')}/api/v1/newsletter/unsubscribe?token={Uri.EscapeDataString(UnsubscribeToken(subscriberId))}";

    private string UnsubscribeToken(Guid subscriberId) => tokens.Create(UnsubscribePurpose, subscriberId.ToString("N"));

    /// <summary>The newsletter state of the account's email, for the account page (nothing without an email).</summary>
    public async Task<AccountNewsletterView> AccountAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await identity.FindAsync(userId);
        if (Normalize(user?.Email) is not { } address)
            return new AccountNewsletterView(null, false, null);
        var status = await db.NewsletterSubscribers.AsNoTracking().Where(s => s.Email == address).Select(s => (NewsletterStatus?)s.Status).FirstOrDefaultAsync(cancellationToken);
        return new AccountNewsletterView(user!.Email, user.EmailConfirmed, status);
    }

    /// <summary>
    /// Subscribing from the account needs no link when the account's email is confirmed (the customer proved it is
    /// theirs); unsubscribing always works.
    /// </summary>
    public async Task<Result<AccountNewsletterView>> SetAccountAsync(string userId, AccountNewsletterRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await identity.FindAsync(userId);
        if (Normalize(user?.Email) is not { } address || (request.Subscribed && !user!.EmailConfirmed))
            return AppError.Validation(EmailUnconfirmedCode, "Confirm the account's email address first.");

        var now = clock.GetUtcNow().UtcDateTime;
        var subscriber = await db.NewsletterSubscribers.FirstOrDefaultAsync(s => s.Email == address, cancellationToken);
        if (request.Subscribed)
        {
            if (subscriber is null)
            {
                subscriber = new NewsletterSubscriber { Email = address, Source = "account" };
                db.NewsletterSubscribers.Add(subscriber);
            }
            if (subscriber.Status != NewsletterStatus.Confirmed)
            {
                subscriber.Status = NewsletterStatus.Confirmed;
                subscriber.ConfirmedUtc = now;
                subscriber.UnsubscribedUtc = null;
            }
            subscriber.Locale = Store.ContentLocale(request.Locale ?? user!.PreferredLocale);
        }
        else if (subscriber is not null && subscriber.Status != NewsletterStatus.Unsubscribed)
        {
            subscriber.Status = NewsletterStatus.Unsubscribed;
            subscriber.UnsubscribedUtc = now;
        }
        await db.SaveChangesAsync(cancellationToken);
        return await AccountAsync(userId, cancellationToken);
    }

    /// <summary>One page of subscribers by status and address, with the count of each status.</summary>
    public async Task<SubscriberPage> ListAsync(NewsletterStatus? status, string? query, int page, CancellationToken cancellationToken = default)
    {
        var all = db.NewsletterSubscribers.AsNoTracking();
        var counts = await all.GroupBy(s => s.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var rows = all;
        if (status is { } wanted)
            rows = rows.Where(s => s.Status == wanted);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var text = query.Trim().ToLowerInvariant();
            rows = rows.Where(s => s.Email.Contains(text));
        }
        page = Math.Max(1, page);
        var total = await rows.CountAsync(cancellationToken);
        var items = await rows.OrderByDescending(s => s.CreatedUtc).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(s => new SubscriberView(s.Id, s.Email, s.Locale, s.Status, s.Source, s.CreatedUtc, s.ConfirmedUtc, s.UnsubscribedUtc))
            .ToListAsync(cancellationToken);
        int count(NewsletterStatus s) => counts.FirstOrDefault(c => c.Key == s)?.Count ?? 0;
        return new SubscriberPage(items, total, page, PageSize, new NewsletterCounts(count(NewsletterStatus.Pending), count(NewsletterStatus.Confirmed), count(NewsletterStatus.Unsubscribed)));
    }

    /// <summary>The confirmed subscribers as CSV for a mailing tool, each with the links that take them off the list.</summary>
    public async Task<string> ExportCsvAsync(CancellationToken cancellationToken = default)
    {
        var subscribers = await db.NewsletterSubscribers.AsNoTracking().Where(s => s.Status == NewsletterStatus.Confirmed)
            .OrderBy(s => s.ConfirmedUtc).ThenBy(s => s.Email).ToListAsync(cancellationToken);
        var csv = new StringBuilder("email,locale,confirmed_utc,source,unsubscribe_url,list_unsubscribe_post_url\r\n");
        foreach (var s in subscribers)
        {
            csv.Append(Cell(s.Email)).Append(',').Append(Cell(s.Locale)).Append(',')
                .Append(s.ConfirmedUtc?.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Append(',')
                .Append(Cell(s.Source)).Append(',').Append(Cell(UnsubscribePageUrl(s))).Append(',').Append(Cell(OneClickUrl(s.Id))).Append("\r\n");
        }
        return csv.ToString();
    }

    /// <summary>Removes an address for good (on request of its owner).</summary>
    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        await db.NewsletterSubscribers.Where(s => s.Id == id).ExecuteDeleteAsync(cancellationToken) > 0
            ? true
            : AppError.NotFound(NotFoundCode, "No such subscriber.");

    /// <summary>Lower-case trimmed address, or null when it is not one.</summary>
    public static string? Normalize(string? address)
    {
        var text = address?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > NewsletterSubscriber.EmailMaxLength
            || !System.Net.Mail.MailAddress.TryCreate(text, out var parsed) || !string.Equals(parsed.Address, text, StringComparison.OrdinalIgnoreCase)
            || !parsed.Host.Contains('.', StringComparison.Ordinal))
            return null;
        return text.ToLowerInvariant();
    }

    private static string Source(string? source) => source is "footer" or "account" or "checkout" or "contact" ? source : "footer";

    /// <summary>A CSV cell: quoted when needed, and never read as a formula by spreadsheets.</summary>
    internal static string Cell(string? value)
    {
        var text = value ?? "";
        if (text.Length > 0 && "=+-@".Contains(text[0], StringComparison.Ordinal))
            text = "'" + text;
        return text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The newsletter confirmation email could not be sent.")]
    private static partial void LogSendFailed(ILogger logger, Exception exception);
}
