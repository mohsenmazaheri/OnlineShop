using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Common;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Customers;

namespace OnlineShop.Application.Messaging;

/// <param name="Website">A field people never see (a trap for bots): filled in = the message is dropped silently.</param>
public sealed record ContactRequest(string Name, string Email, string? PhoneNumber, string Subject, string Body, string? Locale = null, string? Website = null);

public sealed record ContactSummary(Guid Id, long Number, string Name, string Email, string Subject, ContactStatus Status, DateTime CreatedUtc, int Replies);

public sealed record ContactPage(IReadOnlyList<ContactSummary> Items, int Total, int Page, int PageSize, int NewCount);

public sealed record ContactReplyView(string Body, DateTime SentUtc, string? StaffName);

public sealed record ContactDetail(
    Guid Id, long Number, string Name, string Email, string? PhoneNumber, string Subject, string Body, string Locale,
    ContactStatus Status, DateTime CreatedUtc, bool FromCustomer, IReadOnlyList<ContactReplyView> Replies);

public sealed record ContactReplyRequest(string Body);

public sealed record ContactStatusRequest(ContactStatus Status);

/// <summary>
/// The contact form and the staff inbox. A message is stored and, when the shop has a contact email, forwarded there
/// (answering in the mail client reaches the sender). Staff answer from the panel by email. The sender gets no
/// automatic receipt: the form must not be a way to send mail to any address.
/// </summary>
public sealed partial class ContactService(
    IApplicationDbContext db,
    IEmailSender email,
    IAccountIdentity identity,
    ICurrentUser currentUser,
    IStoreSettings settings,
    IOptions<StoreOptions> store,
    TimeProvider clock,
    ILogger<ContactService> logger)
{
    public const string NameRequiredCode = "contact.name_required";
    public const string EmailInvalidCode = "contact.email_invalid";
    public const string SubjectRequiredCode = "contact.subject_required";
    public const string BodyRequiredCode = "contact.body_required";
    public const string TooManyCode = "contact.too_many";
    public const string NotFoundCode = "contact.not_found";
    public const string ReplyRequiredCode = "contact.reply_required";
    public const string SendFailedCode = "contact.send_failed";
    public const int PageSize = 30;

    /// <summary>Messages one address may send in an hour.</summary>
    public const int MaxPerHour = 5;

    /// <summary>
    /// Stores a contact form message for the staff inbox (no receipt is mailed); a filled honeypot field is silently
    /// accepted and dropped (bots learn nothing).
    /// </summary>
    public async Task<Result<bool>> SubmitAsync(ContactRequest request, string? userId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.IsNullOrEmpty(request.Website))
            return true;
        var name = request.Name?.Trim() ?? "";
        var subject = request.Subject?.Trim() ?? "";
        var body = request.Body?.Trim() ?? "";
        if (name.Length is 0 or > ContactMessage.NameMaxLength)
            return AppError.Validation(NameRequiredCode, "Enter your name.");
        if (NewsletterService.Normalize(request.Email) is not { } address)
            return AppError.Validation(EmailInvalidCode, "Enter a valid email address.");
        if (subject.Length is 0 or > ContactMessage.SubjectMaxLength)
            return AppError.Validation(SubjectRequiredCode, "Enter a subject.");
        if (body.Length is < 2 or > ContactMessage.BodyMaxLength)
            return AppError.Validation(BodyRequiredCode, "Write your message.");

        var now = clock.GetUtcNow().UtcDateTime;
        if (await db.ContactMessages.CountAsync(m => m.Email == address && m.CreatedUtc > now.AddHours(-1), cancellationToken) >= MaxPerHour)
            return AppError.TooManyRequests(TooManyCode, "Too many messages; try again later.");

        var phone = request.PhoneNumber?.Trim();
        var message = new ContactMessage
        {
            Name = name,
            Email = address,
            PhoneNumber = string.IsNullOrEmpty(phone) ? null : phone[..Math.Min(phone.Length, 32)],
            Subject = subject,
            Body = body,
            Locale = store.Value.ContentLocale(request.Locale),
            CustomerId = userId,
        };
        for (var attempt = 0; ; attempt++)
        {
            message.Number = (await db.ContactMessages.IgnoreQueryFilters().MaxAsync(m => (long?)m.Number, cancellationToken) ?? 0) + 1;
            db.ContactMessages.Add(message);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (DbUpdateException) when (attempt < 2)
            {
                // Another message took the number at the same moment.
                db.ChangeTracker.Clear();
            }
        }

        if (settings.Values.ContactEmail is { Length: > 0 } shop)
        {
            var locale = store.Value.DefaultLocale;
            var link = new Uri($"{store.Value.PublicUrl.TrimEnd('/')}/{locale}/admin/messages/{message.Id}");
            try
            {
                await email.SendAsync(CustomerEmails.ContactToShop(locale, shop, settings.Name, message.Number, name, address, message.PhoneNumber, subject, body, link), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogForwardFailed(logger, message.Number, ex);
            }
        }
        return true;
    }

    /// <summary>One page of the inbox, newest first, by status and text, with the number of new messages.</summary>
    public async Task<ContactPage> ListAsync(ContactStatus? status, string? query, int page, CancellationToken cancellationToken = default)
    {
        var rows = db.ContactMessages.AsNoTracking();
        var newCount = await rows.CountAsync(m => m.Status == ContactStatus.New, cancellationToken);
        if (status is { } wanted)
            rows = rows.Where(m => m.Status == wanted);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var text = query.Trim();
            var lower = text.ToLowerInvariant();
            rows = long.TryParse(text.TrimStart('#'), out var number)
                ? rows.Where(m => m.Number == number)
                : rows.Where(m => m.Email.Contains(lower) || m.Name.Contains(text) || m.Subject.Contains(text));
        }
        page = Math.Max(1, page);
        var total = await rows.CountAsync(cancellationToken);
        var items = await rows.OrderByDescending(m => m.Number).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(m => new ContactSummary(m.Id, m.Number, m.Name, m.Email, m.Subject, m.Status, m.CreatedUtc, m.Replies.Count))
            .ToListAsync(cancellationToken);
        return new ContactPage(items, total, page, PageSize, newCount);
    }

    /// <summary>A message with the answers staff sent, each with its author's name.</summary>
    public async Task<Result<ContactDetail>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var message = await db.ContactMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (message is null)
            return AppError.NotFound(NotFoundCode, "No such message.");
        var replies = await db.ContactReplies.AsNoTracking().Where(r => r.MessageId == id).OrderBy(r => r.CreatedUtc)
            .Select(r => new { r.Body, r.CreatedUtc, r.StaffUserId }).ToListAsync(cancellationToken);
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var staffId in replies.Select(r => r.StaffUserId).OfType<string>().Distinct())
            names[staffId] = (await identity.FindAsync(staffId))?.DisplayName;
        return new ContactDetail(message.Id, message.Number, message.Name, message.Email, message.PhoneNumber, message.Subject, message.Body,
            message.Locale, message.Status, message.CreatedUtc, message.CustomerId is not null,
            replies.Select(r => new ContactReplyView(r.Body, r.CreatedUtc, r.StaffUserId is { } s ? names.GetValueOrDefault(s) : null)).ToList());
    }

    /// <summary>Emails the answer to the sender (in the message's language) and keeps it; nothing is kept if it could not be sent.</summary>
    public async Task<Result<ContactDetail>> ReplyAsync(Guid id, ContactReplyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var text = request.Body?.Trim() ?? "";
        if (text.Length is 0 or > ContactMessage.BodyMaxLength)
            return AppError.Validation(ReplyRequiredCode, "Write the answer.");
        var message = await db.ContactMessages.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (message is null)
            return AppError.NotFound(NotFoundCode, "No such message.");
        try
        {
            await email.SendAsync(CustomerEmails.ContactReply(message.Locale, message.Email, settings.Name, message.Subject, text, message.Body), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogReplyFailed(logger, message.Number, ex);
            return AppError.Conflict(SendFailedCode, "The answer could not be sent; try again.");
        }
        db.ContactReplies.Add(new ContactReply { MessageId = message.Id, Body = text, StaffUserId = currentUser.UserId });
        message.Status = ContactStatus.Answered;
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Moves the message in the inbox (new, answered, closed); the sender is not told.</summary>
    public async Task<Result<ContactDetail>> SetStatusAsync(Guid id, ContactStatusRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = await db.ContactMessages.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (message is null)
            return AppError.NotFound(NotFoundCode, "No such message.");
        message.Status = request.Status;
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Contact message #{Number} could not be forwarded to the shop.")]
    private static partial void LogForwardFailed(ILogger logger, long number, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The answer to contact message #{Number} could not be sent.")]
    private static partial void LogReplyFailed(ILogger logger, long number, Exception exception);
}
