using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Payments;

namespace OnlineShop.Infrastructure.Payments;

/// <summary>Stripe (section <c>Payments:Stripe</c>): on with a secret key; test mode with an <c>sk_test_</c> key.</summary>
public sealed class StripeOptions
{
    public const string SectionName = "Payments:Stripe";

    /// <summary>The secret API key (<c>sk_live_…</c> or <c>sk_test_…</c>): a secret, environment variable or user-secrets only.</summary>
    public string? SecretKey { get; set; }

    /// <summary>The signing secret of the webhook endpoint (<c>whsec_…</c>); without it webhooks are refused.</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>Comma-separated currencies offered with Stripe (Stripe takes no rials).</summary>
    public string Currencies { get; set; } = "EUR,USD,AMD,GBP,CHF,AED";

    public string ApiUrl { get; set; } = "https://api.stripe.com";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(SecretKey);

    public IReadOnlySet<string> CurrencySet =>
        Currencies.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(c => c.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// Stripe Checkout with manual capture. Starting creates a Checkout Session for the order's amount whose payment is
/// only authorized (<c>capture_method=manual</c>); the customer comes back to <c>?session_id=…</c> (or
/// <c>?canceled=1</c>). Verifying reads the session and its PaymentIntent and captures the money: Stripe only takes
/// what the shop captures, so an order that can no longer be paid is never charged (the authorization lapses).
/// The webhook (<see cref="StripeWebhook"/>) completes payments whose customer never came back.
/// </summary>
public sealed class StripeGateway(HttpClient http, IOptions<StripeOptions> options, TimeProvider clock) : IPaymentGateway
{
    public const string GatewayKey = "stripe";

    /// <summary>Currencies Stripe writes without minor units.</summary>
    private static readonly HashSet<string> ZeroDecimal =
        ["BIF", "CLP", "DJF", "GNF", "JPY", "KMF", "KRW", "MGA", "PYG", "RWF", "UGX", "VND", "VUV", "XAF", "XOF", "XPF"];

    /// <summary>Currencies Stripe writes in thousandths.</summary>
    private static readonly HashSet<string> ThreeDecimal = ["BHD", "JOD", "KWD", "OMR", "TND"];

    /// <summary>Languages of Stripe's payment page this shop also has; others get Stripe's own choice.</summary>
    private static readonly HashSet<string> PageLocales = ["de", "en"];

    public string Key => GatewayKey;

    public string Name => "Stripe";

    public bool IsEnabled => options.Value.IsConfigured;

    public bool Supports(string currency) => options.Value.CurrencySet.Contains(currency);

    /// <summary>An amount in the currency's smallest unit, as Stripe takes it (null when it does not fit).</summary>
    public static long? MinorUnits(decimal amount, string currency)
    {
        var factor = ZeroDecimal.Contains(currency) ? 1m : ThreeDecimal.Contains(currency) ? 1000m : 100m;
        var minor = amount * factor;
        return minor > 0 && decimal.Truncate(minor) == minor ? (long)minor : null;
    }

    public async Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (MinorUnits(request.Amount, request.Currency) is not { } minor)
            return GatewayStartResult.Failed("amount_invalid");
        var fields = new List<KeyValuePair<string, string>>
        {
            new("mode", "payment"),
            new("client_reference_id", request.PaymentId.ToString()),
            new("metadata[payment_id]", request.PaymentId.ToString()),
            new("metadata[order]", request.OrderNumber.ToString(CultureInfo.InvariantCulture)),
            new("line_items[0][quantity]", "1"),
            new("line_items[0][price_data][currency]", request.Currency.ToLowerInvariant()),
            new("line_items[0][price_data][unit_amount]", minor.ToString(CultureInfo.InvariantCulture)),
            new("line_items[0][price_data][product_data][name]", request.Description),
            new("payment_intent_data[capture_method]", "manual"),
            new("payment_intent_data[metadata][payment_id]", request.PaymentId.ToString()),
            new("success_url", request.ReturnUrl + "?session_id={CHECKOUT_SESSION_ID}"),
            new("cancel_url", request.ReturnUrl + "?canceled=1"),
            new("locale", PageLocales.Contains(request.Locale) ? request.Locale : "auto"),
            // Stripe's shortest session; the order's items stay held at least as long (Payments:SessionMinutes).
            new("expires_at", clock.GetUtcNow().AddMinutes(31).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
        };
        if (!string.IsNullOrEmpty(request.Email))
            fields.Add(new("customer_email", request.Email));

        using var response = await SendAsync(HttpMethod.Post, "/v1/checkout/sessions", fields, $"start-{request.PaymentId}", cancellationToken);
        var answer = await ReadAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return GatewayStartResult.Failed(ErrorOf(answer, response.StatusCode));
        var id = Text(answer, "id");
        var url = Text(answer, "url");
        return id is null || url is null ? GatewayStartResult.Failed("no_session") : GatewayStartResult.Started(id, PaymentRedirect.Get(url));
    }

    public async Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // The session is always this attempt's own (stored when it started); what the browser brings is only checked
        // against it. Even "canceled" reads the session: a customer who paid and then pressed back is still paid.
        var sessionId = request.Reference;
        var returned = request.Callback.GetValueOrDefault("session_id");
        if (string.IsNullOrEmpty(sessionId) || (returned is not null && returned != sessionId))
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "session_mismatch");

        using var read = await SendAsync(HttpMethod.Get,
            $"/v1/checkout/sessions/{Uri.EscapeDataString(sessionId)}?expand[]=payment_intent&expand[]=payment_intent.latest_charge", null, null, cancellationToken);
        if (Undecided(read.StatusCode))
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: $"http_{(int)read.StatusCode}");
        var session = await ReadAsync(read, cancellationToken);
        if (!read.IsSuccessStatusCode)
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: ErrorOf(session, read.StatusCode));
        if (Text(session, "client_reference_id") != request.PaymentId.ToString())
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "session_mismatch");
        var status = Text(session, "status");
        if (status == "expired")
            return new GatewayVerifyResult(GatewayOutcome.Canceled, Failure: "expired");
        // Still open: the customer left Stripe's page without paying.
        if (status == "open")
            return new GatewayVerifyResult(GatewayOutcome.Canceled, Failure: "canceled");
        if (status != "complete" || Field(session, "payment_intent") is not { ValueKind: JsonValueKind.Object } intent)
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: $"session_{status}");

        var expected = MinorUnits(request.Amount, request.Currency);
        if (Number(intent, "amount") != expected || !string.Equals(Text(intent, "currency"), request.Currency, StringComparison.OrdinalIgnoreCase))
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "amount_mismatch");
        var intentId = Text(intent, "id")!;
        var card = CardOf(intent);
        switch (Text(intent, "status"))
        {
            case "succeeded":
                return new GatewayVerifyResult(GatewayOutcome.Paid, intentId, card);
            case "requires_capture":
                break;
            case "canceled":
                return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "intent_canceled");
            default:
                return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: $"intent_{Text(intent, "status")}");
        }

        using var capture = await SendAsync(HttpMethod.Post, $"/v1/payment_intents/{Uri.EscapeDataString(intentId)}/capture", [], $"capture-{request.PaymentId}", cancellationToken);
        if (Undecided(capture.StatusCode))
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: $"http_{(int)capture.StatusCode}");
        var captured = await ReadAsync(capture, cancellationToken);
        return capture.IsSuccessStatusCode && Text(captured, "status") == "succeeded"
            ? new GatewayVerifyResult(GatewayOutcome.Paid, intentId, card)
            : new GatewayVerifyResult(GatewayOutcome.Failed, Failure: ErrorOf(captured, capture.StatusCode));
    }

    public bool CanRefund => true;

    /// <summary>A refund of the captured PaymentIntent (<c>POST /v1/refunds</c>), once per idempotency key.</summary>
    public async Task<GatewayRefundResult> RefundAsync(GatewayRefundRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrEmpty(request.TransactionId) || MinorUnits(request.Amount, request.Currency) is not { } minor)
            return new GatewayRefundResult(RefundOutcome.Failed, Failure: "amount_invalid");
        List<KeyValuePair<string, string>> fields =
        [
            new("payment_intent", request.TransactionId),
            new("amount", minor.ToString(CultureInfo.InvariantCulture)),
            new("metadata[payment_id]", request.PaymentId.ToString()),
        ];
        using var response = await SendAsync(HttpMethod.Post, "/v1/refunds", fields, request.IdempotencyKey, cancellationToken);
        if (Undecided(response.StatusCode))
            return new GatewayRefundResult(RefundOutcome.Unknown, Failure: $"http_{(int)response.StatusCode}");
        var answer = await ReadAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return new GatewayRefundResult(RefundOutcome.Failed, Failure: ErrorOf(answer, response.StatusCode));
        return Text(answer, "status") switch
        {
            "succeeded" => new GatewayRefundResult(RefundOutcome.Refunded, Text(answer, "id")),
            "pending" or "requires_action" => new GatewayRefundResult(RefundOutcome.Pending, Text(answer, "id")),
            var other => new GatewayRefundResult(RefundOutcome.Failed, Failure: $"refund_{other ?? "missing"}"),
        };
    }

    /// <summary>Stripe could not answer now (rate limit, server error): ask again later.</summary>
    private static bool Undecided(HttpStatusCode status) => status == HttpStatusCode.TooManyRequests || (int)status >= 500;

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, List<KeyValuePair<string, string>>? form, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var request = new HttpRequestMessage(method, settings.ApiUrl.TrimEnd('/') + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.SecretKey);
        // A repeated start or capture (a retry after a lost answer) is done once by Stripe.
        if (idempotencyKey is not null)
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (form is not null)
            request.Content = new FormUrlEncodedContent(form);
        return await http.SendAsync(request, cancellationToken);
    }

    /// <summary>"visa •••• 4242" from the charge of the PaymentIntent, when Stripe sent it.</summary>
    private static string? CardOf(JsonElement intent)
    {
        if (Field(intent, "latest_charge") is not { ValueKind: JsonValueKind.Object } charge
            || Field(charge, "payment_method_details") is not { ValueKind: JsonValueKind.Object } details
            || Field(details, "card") is not { ValueKind: JsonValueKind.Object } card)
            return null;
        return Text(card, "last4") is { } last4 ? $"{Text(card, "brand")} •••• {last4}".Trim() : null;
    }

    private static string ErrorOf(JsonElement answer, HttpStatusCode status) =>
        Field(answer, "error") is { ValueKind: JsonValueKind.Object } error
            ? Text(error, "code") ?? Text(error, "type") ?? $"http_{(int)status}"
            : $"http_{(int)status}";

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        }
        catch (JsonException)
        {
            return default;
        }
    }

    internal static JsonElement? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    internal static string? Text(JsonElement element, string name) =>
        Field(element, name) is { ValueKind: JsonValueKind.String or JsonValueKind.Number } value ? value.ToString() : null;

    private static long? Number(JsonElement element, string name) =>
        Field(element, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : null;
}

/// <summary>
/// Stripe's webhook: checks the <c>Stripe-Signature</c> header (HMAC-SHA256 of "{t}.{body}" with the endpoint's
/// signing secret, at most five minutes old) and reads which attempt a Checkout Session event is about.
/// </summary>
public sealed class StripeWebhook(IOptions<StripeOptions> options, TimeProvider clock)
{
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    /// <summary>A Checkout Session event for one of the shop's attempts: what to complete it with.</summary>
    public sealed record SessionEvent(Guid PaymentId, IReadOnlyDictionary<string, string> Callback);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.WebhookSecret);

    public bool IsSigned(string payload, string? signatureHeader)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var secret = options.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signatureHeader))
            return false;
        string? timestamp = null;
        var signatures = new List<string>();
        foreach (var part in signatureHeader.Split(',', StringSplitOptions.TrimEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2)
                continue;
            if (pair[0] == "t")
                timestamp = pair[1];
            else if (pair[0] == "v1")
                signatures.Add(pair[1]);
        }
        if (!long.TryParse(timestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            || (clock.GetUtcNow() - DateTimeOffset.FromUnixTimeSeconds(seconds)).Duration() > Tolerance)
            return false;
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));
        return signatures.Any(s => s.Length == expected.Length * 2 && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(s), expected));
    }

    /// <summary>
    /// The attempt a completed or expired Checkout Session belongs to (null: another event, or not one of the shop's).
    /// </summary>
    public static SessionEvent? Read(string payload)
    {
        JsonElement root;
        try
        {
            root = JsonElement.Parse(payload);
        }
        catch (JsonException)
        {
            return null;
        }
        var type = StripeGateway.Text(root, "type");
        if (StripeGateway.Field(root, "data") is not { } data || StripeGateway.Field(data, "object") is not { } session)
            return null;
        if (!Guid.TryParse(StripeGateway.Text(session, "client_reference_id"), out var paymentId) || StripeGateway.Text(session, "id") is not { } sessionId)
            return null;
        return type switch
        {
            "checkout.session.completed" or "checkout.session.async_payment_succeeded" =>
                new SessionEvent(paymentId, new Dictionary<string, string> { ["session_id"] = sessionId }),
            "checkout.session.expired" => new SessionEvent(paymentId, new Dictionary<string, string> { ["canceled"] = "1" }),
            _ => null,
        };
    }
}
