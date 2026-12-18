using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Sales;

/// <summary>Where one payment attempt stands; only <see cref="Succeeded"/> marks the order paid.</summary>
public enum PaymentStatus
{
    /// <summary>The customer was sent to the gateway; the shop waits for them to come back.</summary>
    Started,

    /// <summary>They came back and the shop is asking the gateway to confirm (claimed by one request only).</summary>
    Verifying,

    /// <summary>The gateway confirmed the money: the order was marked paid.</summary>
    Succeeded,

    /// <summary>The gateway refused or the payment could not be confirmed (an unconfirmed payment is given back by the gateway).</summary>
    Failed,

    /// <summary>The customer gave up at the gateway.</summary>
    Canceled,

    /// <summary>The customer never came back.</summary>
    Expired,
}

/// <summary>
/// One attempt to pay an order online. The order is paid only after the gateway confirms the money on the server
/// (rule 5): coming back from the gateway is not enough. An order may have several attempts (the customer gave up
/// and tried again); at most one of them succeeds, because confirming first claims the attempt and requires the order
/// still to wait for its payment.
/// </summary>
public class Payment : BaseEntity
{
    public const int MaxPerOrder = 10;

    public Guid OrderId { get; set; }

    /// <summary>The gateway's key ("zarinpal", "stripe", "test").</summary>
    public string Gateway { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public string Currency { get; set; } = string.Empty;

    public PaymentStatus Status { get; set; } = PaymentStatus.Started;

    /// <summary>The language of the page the customer started from: they come back to it.</summary>
    public string Locale { get; set; } = string.Empty;

    /// <summary>The gateway's id of this attempt (an authority, token or session id), known after the start.</summary>
    public string? Reference { get; set; }

    /// <summary>The gateway's id of the confirmed payment (reference or tracking number), for staff and the customer.</summary>
    public string? TransactionId { get; set; }

    /// <summary>The masked card number the gateway reports (personal data: blanked when the account is erased).</summary>
    public string? CardMask { get; set; }

    /// <summary>Why it failed (the gateway's code or a reason of the shop), for staff.</summary>
    public string? Failure { get; set; }

    public DateTime StartedUtc { get; set; }

    public DateTime? CompletedUtc { get; set; }
}
