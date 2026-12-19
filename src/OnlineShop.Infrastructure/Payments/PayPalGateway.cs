using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Payments;

namespace OnlineShop.Infrastructure.Payments;

/// <summary>PayPal (section <c>Payments:PayPal</c>): on with a REST app's client id and secret; the sandbox for trying it.</summary>
public sealed class PayPalOptions
{
    public const string SectionName = "Payments:PayPal";

    public const string LiveUrl = "https://api-m.paypal.com";
    public const string SandboxUrl = "https://api-m.sandbox.paypal.com";

    public string? ClientId { get; set; }

    /// <summary>The REST app's secret: environment variable or user-secrets only.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>The id of the webhook PayPal shows for {SITE_URL}/api/v1/payments/paypal/webhook; without it webhooks are refused.</summary>
    public string? WebhookId { get; set; }

    public bool Sandbox { get; set; }

    /// <summary>Comma-separated currencies offered with PayPal (PayPal takes neither rials nor drams).</summary>
    public string Currencies { get; set; } = "EUR,USD,GBP,CHF";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public string ApiUrl => Sandbox ? SandboxUrl : LiveUrl;

    public IReadOnlySet<string> CurrencySet =>
        Currencies.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(c => c.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
}

/// <summary>The REST app's access token, kept until shortly before it ends (one per process).</summary>
public sealed class PayPalAccessTokens(TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public void Dispose() => _lock.Dispose();
    private (string ClientId, string Token, DateTimeOffset Until)? _current;

    public async Task<string?> GetAsync(HttpClient http, PayPalOptions settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(settings);
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_current is { } c && c.ClientId == settings.ClientId && c.Until > clock.GetUtcNow())
                return c.Token;
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{settings.ApiUrl}/v1/oauth2/token")
            {
                Content = new FormUrlEncodedContent([new("grant_type", "client_credentials")]),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.ClientId}:{settings.ClientSecret}")));
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return null;
            var answer = JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var token = PayPalJson.Text(answer, "access_token");
            var seconds = PayPalJson.Field(answer, "expires_in") is { ValueKind: JsonValueKind.Number } e && e.TryGetInt32(out var s) ? s : 300;
            if (token is null)
                return null;
            _current = (settings.ClientId!, token, clock.GetUtcNow().AddSeconds(Math.Max(60, seconds - 60)));
            return token;
        }
        finally
        {
            _lock.Release();
        }
    }
}

/// <summary>Null-safe reads of PayPal's JSON answers (a missing field and an explicit null mean the same).</summary>
internal static class PayPalJson
{
    public static JsonElement? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    public static string? Text(JsonElement element, string name) =>
        Field(element, name) is { ValueKind: JsonValueKind.String or JsonValueKind.Number } value ? value.ToString() : null;

    public static JsonElement? First(JsonElement element, string name) =>
        Field(element, name) is { ValueKind: JsonValueKind.Array } list && list.GetArrayLength() > 0 ? list[0] : null;
}

/// <summary>
/// PayPal Checkout (REST, Orders v2, intent CAPTURE). Starting creates an order for the amount (custom id = the
/// attempt) and sends the customer to its approval page; they come back with <c>?token={order id}</c> (or to
/// <c>?canceled=1</c>). Verifying reads the order, checks it is this attempt's and the amount, and captures it:
/// PayPal takes nothing before the capture, so an approved order the shop no longer wants simply expires. A capture
/// PayPal still holds (pending review) is asked again later; the webhook completes it.
/// </summary>
public sealed class PayPalGateway(HttpClient http, IOptions<PayPalOptions> options, PayPalAccessTokens tokens) : IPaymentGateway
{
    public const string GatewayKey = "paypal";

    /// <summary>Currencies PayPal writes without decimals.</summary>
    private static readonly HashSet<string> WholeCurrencies = ["HUF", "JPY", "TWD"];

    private static readonly Dictionary<string, string> PageLocales = new(StringComparer.Ordinal) { ["de"] = "de-DE", ["en"] = "en-US" };

    public string Key => GatewayKey;

    public string Name => "PayPal";

    public bool IsEnabled => options.Value.IsConfigured;

    public bool Supports(string currency) => options.Value.CurrencySet.Contains(currency);

    /// <summary>The amount as PayPal writes it ("125.50"; "1200" for yen); null when it does not fit.</summary>
    public static string? Value(decimal amount, string currency)
    {
        var decimals = WholeCurrencies.Contains(currency) ? 0 : 2;
        return amount > 0 && Math.Round(amount, decimals) == amount ? amount.ToString(decimals == 0 ? "0" : "0.00", CultureInfo.InvariantCulture) : null;
    }

    public async Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Value(request.Amount, request.Currency) is not { } value)
            return GatewayStartResult.Failed("amount_invalid");
        var context = new Dictionary<string, object?>
        {
            ["return_url"] = request.ReturnUrl,
            ["cancel_url"] = request.ReturnUrl + "?canceled=1",
            ["user_action"] = "PAY_NOW",
            ["shipping_preference"] = "NO_SHIPPING",
        };
        if (PageLocales.TryGetValue(request.Locale, out var locale))
            context["locale"] = locale;
        var body = new Dictionary<string, object?>
        {
            ["intent"] = "CAPTURE",
            ["purchase_units"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["reference_id"] = request.OrderNumber.ToString(CultureInfo.InvariantCulture),
                    ["custom_id"] = request.PaymentId.ToString(),
                    ["description"] = request.Description,
                    ["amount"] = new Dictionary<string, string> { ["currency_code"] = request.Currency, ["value"] = value },
                },
            },
            ["payment_source"] = new Dictionary<string, object?> { ["paypal"] = new Dictionary<string, object?> { ["experience_context"] = context } },
        };

        using var response = await SendAsync(HttpMethod.Post, "/v2/checkout/orders", JsonSerializer.Serialize(body), $"start-{request.PaymentId}", cancellationToken);
        if (response is null)
            return GatewayStartResult.Failed("unauthorized");
        var answer = await ReadAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return GatewayStartResult.Failed(ErrorOf(answer, response.StatusCode));
        var id = PayPalJson.Text(answer, "id");
        var approve = PayPalJson.Field(answer, "links") is { ValueKind: JsonValueKind.Array } links
            ? links.EnumerateArray().FirstOrDefault(l => PayPalJson.Text(l, "rel") is "payer-action" or "approve") : default;
        var url = approve.ValueKind == JsonValueKind.Object ? PayPalJson.Text(approve, "href") : null;
        return id is null || url is null ? GatewayStartResult.Failed("no_approval_link") : GatewayStartResult.Started(id, PaymentRedirect.Get(url));
    }

    public async Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Always this attempt's own order; what the browser brings is only checked against it.
        var orderId = request.Reference;
        var returned = request.Callback.GetValueOrDefault("token");
        if (string.IsNullOrEmpty(orderId) || (returned is not null && returned != orderId))
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "order_mismatch");

        var (order, problem) = await ReadOrderAsync(orderId, cancellationToken);
        if (problem is not null)
            return problem;
        if (PayPalJson.First(order, "purchase_units") is not { } unit || PayPalJson.Text(unit, "custom_id") != request.PaymentId.ToString())
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "order_mismatch");
        if (PayPalJson.Field(unit, "amount") is not { } amount
            || PayPalJson.Text(amount, "value") != Value(request.Amount, request.Currency) || PayPalJson.Text(amount, "currency_code") != request.Currency)
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "amount_mismatch");

        switch (PayPalJson.Text(order, "status"))
        {
            case "COMPLETED":
                return Captured(order);
            case "APPROVED":
                break;
            case "VOIDED":
                return new GatewayVerifyResult(GatewayOutcome.Canceled, Failure: "voided");
            default:
                // CREATED / PAYER_ACTION_REQUIRED: the customer came back without approving.
                return new GatewayVerifyResult(GatewayOutcome.Canceled, Failure: PayPalJson.Text(order, "status")?.ToLowerInvariant());
        }

        using var capture = await SendAsync(HttpMethod.Post, $"/v2/checkout/orders/{Uri.EscapeDataString(orderId)}/capture", "{}", $"capture-{request.PaymentId}", cancellationToken);
        if (capture is null || Undecided(capture.StatusCode))
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: capture is null ? "unauthorized" : $"http_{(int)capture.StatusCode}");
        var captured = await ReadAsync(capture, cancellationToken);
        if (capture.IsSuccessStatusCode)
            return Captured(captured);
        if (ErrorOf(captured, capture.StatusCode) == "ORDER_ALREADY_CAPTURED")
        {
            var (again, failed) = await ReadOrderAsync(orderId, cancellationToken);
            return failed ?? Captured(again);
        }
        return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: ErrorOf(captured, capture.StatusCode));
    }

    public bool CanRefund => true;

    /// <summary>A refund of the capture (<c>POST /v2/payments/captures/{id}/refund</c>), once per request id.</summary>
    public async Task<GatewayRefundResult> RefundAsync(GatewayRefundRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrEmpty(request.TransactionId) || Value(request.Amount, request.Currency) is not { } value)
            return new GatewayRefundResult(RefundOutcome.Failed, Failure: "amount_invalid");
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["amount"] = new Dictionary<string, string> { ["value"] = value, ["currency_code"] = request.Currency },
            ["custom_id"] = request.PaymentId.ToString(),
        });
        using var response = await SendAsync(HttpMethod.Post, $"/v2/payments/captures/{Uri.EscapeDataString(request.TransactionId)}/refund", body, request.IdempotencyKey, cancellationToken);
        if (response is null || Undecided(response.StatusCode))
            return new GatewayRefundResult(RefundOutcome.Unknown, Failure: response is null ? "unauthorized" : $"http_{(int)response.StatusCode}");
        var answer = await ReadAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return new GatewayRefundResult(RefundOutcome.Failed, Failure: ErrorOf(answer, response.StatusCode));
        return PayPalJson.Text(answer, "status") switch
        {
            "COMPLETED" => new GatewayRefundResult(RefundOutcome.Refunded, PayPalJson.Text(answer, "id")),
            "PENDING" => new GatewayRefundResult(RefundOutcome.Pending, PayPalJson.Text(answer, "id")),
            var other => new GatewayRefundResult(RefundOutcome.Failed, Failure: $"refund_{other?.ToLowerInvariant() ?? "missing"}"),
        };
    }

    /// <summary>Checks a webhook with PayPal (the raw event goes back unchanged, as PayPal signed it).</summary>
    public async Task<bool> IsSignedAsync(string payload, Func<string, string?> header, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(header);
        var webhookId = options.Value.WebhookId;
        string[] names = ["PAYPAL-TRANSMISSION-ID", "PAYPAL-TRANSMISSION-TIME", "PAYPAL-CERT-URL", "PAYPAL-AUTH-ALGO", "PAYPAL-TRANSMISSION-SIG"];
        var values = names.Select(header).ToArray();
        if (string.IsNullOrWhiteSpace(webhookId) || values.Any(string.IsNullOrEmpty))
            return false;
        try
        {
            using (JsonDocument.Parse(payload)) { }
        }
        catch (JsonException)
        {
            return false;
        }
        var body = new StringBuilder("{")
            .Append("\"transmission_id\":").Append(JsonSerializer.Serialize(values[0])).Append(',')
            .Append("\"transmission_time\":").Append(JsonSerializer.Serialize(values[1])).Append(',')
            .Append("\"cert_url\":").Append(JsonSerializer.Serialize(values[2])).Append(',')
            .Append("\"auth_algo\":").Append(JsonSerializer.Serialize(values[3])).Append(',')
            .Append("\"transmission_sig\":").Append(JsonSerializer.Serialize(values[4])).Append(',')
            .Append("\"webhook_id\":").Append(JsonSerializer.Serialize(webhookId)).Append(',')
            .Append("\"webhook_event\":").Append(payload)
            .Append('}').ToString();
        using var response = await SendAsync(HttpMethod.Post, "/v1/notifications/verify-webhook-signature", body, null, cancellationToken);
        if (response is null || !response.IsSuccessStatusCode)
            return false;
        return PayPalJson.Text(await ReadAsync(response, cancellationToken), "verification_status") == "SUCCESS";
    }

    public bool WebhooksConfigured => options.Value.IsConfigured && !string.IsNullOrWhiteSpace(options.Value.WebhookId);

    /// <summary>The attempt a webhook event is about, with what to complete it with (null: another event).</summary>
    public static (Guid PaymentId, IReadOnlyDictionary<string, string> Callback)? Read(string payload)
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
        if (PayPalJson.Field(root, "resource") is not { } resource)
            return null;
        string? orderId;
        string? custom;
        switch (PayPalJson.Text(root, "event_type"))
        {
            case "CHECKOUT.ORDER.APPROVED":
                orderId = PayPalJson.Text(resource, "id");
                custom = PayPalJson.First(resource, "purchase_units") is { } unit ? PayPalJson.Text(unit, "custom_id") : null;
                break;
            case "PAYMENT.CAPTURE.COMPLETED":
                orderId = PayPalJson.Field(resource, "supplementary_data") is { } data && PayPalJson.Field(data, "related_ids") is { } ids
                    ? PayPalJson.Text(ids, "order_id") : null;
                custom = PayPalJson.Text(resource, "custom_id");
                break;
            default:
                return null;
        }
        return orderId is not null && Guid.TryParse(custom, out var paymentId)
            ? (paymentId, new Dictionary<string, string> { ["token"] = orderId })
            : null;
    }

    private static GatewayVerifyResult Captured(JsonElement order)
    {
        var capture = PayPalJson.First(order, "purchase_units") is { } unit && PayPalJson.Field(unit, "payments") is { } payments
            ? PayPalJson.First(payments, "captures") : null;
        var status = capture is { } c ? PayPalJson.Text(c, "status") : null;
        return status switch
        {
            "COMPLETED" => new GatewayVerifyResult(GatewayOutcome.Paid, PayPalJson.Text(capture!.Value, "id")),
            // PayPal still holds it (a review): asked again later, or completed by the webhook.
            "PENDING" => new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: "capture_pending"),
            _ => new GatewayVerifyResult(GatewayOutcome.Failed, Failure: $"capture_{status?.ToLowerInvariant() ?? "missing"}"),
        };
    }

    private async Task<(JsonElement Order, GatewayVerifyResult? Problem)> ReadOrderAsync(string orderId, CancellationToken cancellationToken)
    {
        using var read = await SendAsync(HttpMethod.Get, $"/v2/checkout/orders/{Uri.EscapeDataString(orderId)}", null, null, cancellationToken);
        if (read is null || Undecided(read.StatusCode))
            return (default, new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: read is null ? "unauthorized" : $"http_{(int)read.StatusCode}"));
        var order = await ReadAsync(read, cancellationToken);
        return read.IsSuccessStatusCode ? (order, null) : (order, new GatewayVerifyResult(GatewayOutcome.Failed, Failure: ErrorOf(order, read.StatusCode)));
    }

    private static bool Undecided(HttpStatusCode status) => status == HttpStatusCode.TooManyRequests || (int)status >= 500;

    /// <summary>One API call with the app's access token; null when no token could be had.</summary>
    private async Task<HttpResponseMessage?> SendAsync(HttpMethod method, string path, string? json, string? requestId, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (await tokens.GetAsync(http, settings, cancellationToken) is not { } token)
            return null;
        using var request = new HttpRequestMessage(method, settings.ApiUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // A repeated create or capture (a retry after a lost answer) is done once by PayPal.
        if (requestId is not null)
            request.Headers.Add("PayPal-Request-Id", requestId);
        if (json is not null)
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return await http.SendAsync(request, cancellationToken);
    }

    private static string ErrorOf(JsonElement answer, HttpStatusCode status) =>
        (PayPalJson.First(answer, "details") is { } detail ? PayPalJson.Text(detail, "issue") : null)
        ?? PayPalJson.Text(answer, "name") ?? PayPalJson.Text(answer, "error") ?? $"http_{(int)status}";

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
}
