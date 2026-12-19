using System.ComponentModel.DataAnnotations;

namespace OnlineShop.Application.Payments;

/// <summary>Settings of online payments (section <c>Payments</c>); each gateway has its own subsection.</summary>
public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>
    /// How long a customer may stay at the gateway: starting a payment keeps the order's items held at least this
    /// long, so the order is never canceled while they pay.
    /// </summary>
    [Range(5, 120)]
    public int SessionMinutes { get; set; } = 20;

    /// <summary>The fake gateway for development (works only on a developer's own machine, never in a shop).</summary>
    public TestGatewayOptions Test { get; set; } = new();
}

/// <summary>
/// The built-in test gateway (<c>Payments:Test</c>): a fake bank page for trying checkout; only offered when enabled
/// and the shop runs locally in Development.
/// </summary>
public sealed class TestGatewayOptions
{
    public bool Enabled { get; set; }
}

/// <summary>Stable error codes of payments (translated by the web app under orders.errors).</summary>
public static class PaymentErrors
{
    public const string NotPayable = "payment.not_payable";
    public const string GatewayInvalid = "payment.gateway_invalid";
    public const string TooMany = "payment.too_many";
    public const string GatewayFailed = "payment.gateway_failed";
}

/// <summary>How the browser goes to the gateway's page.</summary>
public enum PaymentRedirectMethod
{
    Get,
    Post,
}

/// <summary>Where the browser goes to pay: an address, or a form posted to it (some banks want a POST).</summary>
public sealed record PaymentRedirect(string Url, PaymentRedirectMethod Method, IReadOnlyDictionary<string, string> Fields)
{
    public static PaymentRedirect Get(string url) => new(url, PaymentRedirectMethod.Get, new Dictionary<string, string>());
}

/// <summary>What a gateway needs to start a payment.</summary>
/// <param name="PaymentId">The shop's id of the attempt (also in <paramref name="ReturnUrl"/>).</param>
/// <param name="ReturnUrl">Where the gateway sends the customer back (GET or POST).</param>
/// <param name="Description">A short text for the gateway's page ("Order 1001").</param>
public sealed record GatewayStartRequest(
    Guid PaymentId, long OrderNumber, decimal Amount, string Currency, string ReturnUrl, string Locale, string? Email, string? PhoneNumber, string Description);

/// <summary>The started payment: the gateway's id of it, and where the browser goes; or why it could not start.</summary>
public sealed record GatewayStartResult(string? Reference, PaymentRedirect? Redirect, string? Failure)
{
    public static GatewayStartResult Started(string reference, PaymentRedirect redirect) => new(reference, redirect, null);

    public static GatewayStartResult Failed(string failure) => new(null, null, failure);
}

/// <summary>What a gateway needs to confirm a payment: the attempt and the fields it sent back with the customer.</summary>
public sealed record GatewayVerifyRequest(Guid PaymentId, string? Reference, decimal Amount, string Currency, IReadOnlyDictionary<string, string> Callback);

/// <summary>What the gateway said when asked to confirm a payment.</summary>
public enum GatewayOutcome
{
    /// <summary>The gateway confirmed the money for this amount.</summary>
    Paid,

    /// <summary>The gateway refused the payment.</summary>
    Failed,

    /// <summary>The customer gave up at the gateway.</summary>
    Canceled,

    /// <summary>The gateway could not be asked (network, timeout): try again later.</summary>
    Unknown,
}

public sealed record GatewayVerifyResult(GatewayOutcome Outcome, string? TransactionId = null, string? CardMask = null, string? Failure = null);

/// <summary>
/// One payment gateway (Strategy). Starting registers the payment with the gateway and says where the customer goes;
/// verifying asks the gateway on the server whether the money arrived, and confirms (settles, captures) it. A
/// gateway gives back money that the shop never confirmed, so the shop only verifies while the order can still be
/// paid.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Stable lower-case key, stored with each payment ("zarinpal").</summary>
    string Key { get; }

    /// <summary>The gateway's own name ("ZarinPal"), shown when the web app has no translation for the key.</summary>
    string Name { get; }

    /// <summary>Configured (credentials present) and switched on.</summary>
    bool IsEnabled { get; }

    /// <summary>Whether the gateway can take payments in this currency (orders in others never offer it).</summary>
    bool Supports(string currency);

    /// <summary>Registers the payment with the gateway; no money moves yet.</summary>
    Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks the gateway, on the server, whether the money arrived for this amount and currency, and confirms it. Never
    /// trusts the fields the browser brought back on their own.
    /// </summary>
    Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default);

    /// <summary>The gateway can pay money back through its API (otherwise staff refund by hand).</summary>
    bool CanRefund => false;

    /// <summary>Pays (part of) a confirmed payment back to the customer.</summary>
    Task<GatewayRefundResult> RefundAsync(GatewayRefundRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new GatewayRefundResult(RefundOutcome.Failed, Failure: "not_supported"));
}

/// <summary>What a gateway needs to refund: the confirmed payment and the amount (in the payment's currency).</summary>
/// <param name="IdempotencyKey">The same for a retry of the same refund, so the gateway pays back only once.</param>
/// <param name="TransactionId">The gateway's id of the confirmed payment (PaymentIntent, capture …).</param>
public sealed record GatewayRefundRequest(Guid PaymentId, string IdempotencyKey, string? TransactionId, string? Reference, decimal Amount, string Currency);

/// <summary>What the gateway said to a refund.</summary>
public enum RefundOutcome
{
    /// <summary>The money goes back.</summary>
    Refunded,

    /// <summary>The gateway accepted the refund and finishes it later.</summary>
    Pending,

    Failed,

    /// <summary>The gateway could not be asked: nothing is recorded; trying again repeats the same refund.</summary>
    Unknown,
}

public sealed record GatewayRefundResult(RefundOutcome Outcome, string? Reference = null, string? Failure = null);

/// <summary>A gateway the customer can choose.</summary>
public sealed record PaymentGatewayView(string Key, string Name);
