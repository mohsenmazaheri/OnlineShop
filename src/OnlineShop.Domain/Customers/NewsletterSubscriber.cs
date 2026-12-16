using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Customers;

public enum NewsletterStatus
{
    /// <summary>Asked to subscribe; the confirmation link is not used yet (double opt-in).</summary>
    Pending,

    Confirmed,

    Unsubscribed,
}

/// <summary>
/// An email address on the newsletter list. Subscribing needs the link sent to the address (double opt-in), so a
/// stranger cannot add someone else; unsubscribing works with one click from any newsletter. Personal data: exported
/// and erased with the account of the same email, and deleted (not soft deleted) by staff.
/// </summary>
public sealed class NewsletterSubscriber : BaseEntity
{
    public const int EmailMaxLength = 256;

    /// <summary>Lower case, trimmed (unique).</summary>
    public required string Email { get; set; }

    /// <summary>The language the subscriber asked in, for the confirmation and later newsletters.</summary>
    public string Locale { get; set; } = string.Empty;

    public NewsletterStatus Status { get; set; }

    /// <summary>Where the request came from: "footer", "account".</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>When the last confirmation email was sent (at most one every few minutes).</summary>
    public DateTime? ConfirmationSentUtc { get; set; }

    /// <summary>When the address was confirmed (kept as proof of consent).</summary>
    public DateTime? ConfirmedUtc { get; set; }

    public DateTime? UnsubscribedUtc { get; set; }
}
