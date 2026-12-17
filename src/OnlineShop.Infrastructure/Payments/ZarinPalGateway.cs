using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Payments;

namespace OnlineShop.Infrastructure.Payments;

/// <summary>ZarinPal (section <c>Payments:ZarinPal</c>): on with a merchant id; the sandbox for trying it out.</summary>
public sealed class ZarinPalOptions
{
    public const string SectionName = "Payments:ZarinPal";

    public const string ProductionUrl = "https://payment.zarinpal.com";
    public const string SandboxUrl = "https://sandbox.zarinpal.com";

    /// <summary>The merchant id (36 characters) from the ZarinPal panel; empty: ZarinPal is off.</summary>
    /// <remarks>
    /// A regular expression, not <c>StringLength</c>: it lets an empty value through, which is how the Docker stack passes
    /// an unset merchant id (<c>${ZARINPAL_MERCHANT_ID:-}</c>); a length rule refused it and the API never started.
    /// </remarks>
    [RegularExpression("^.{36}$", ErrorMessage = "Payments:ZarinPal:MerchantId must be the 36-character merchant id.")]
    public string? MerchantId { get; set; }

    /// <summary>Use ZarinPal's sandbox (no money moves).</summary>
    public bool Sandbox { get; set; }

    /// <summary>Only if ZarinPal moves its gateway: the address the API and the payment page are under.</summary>
    public string? BaseUrl { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(MerchantId);

    public string Address => (string.IsNullOrWhiteSpace(BaseUrl) ? Sandbox ? SandboxUrl : ProductionUrl : BaseUrl).TrimEnd('/');
}

/// <summary>
/// ZarinPal REST v4. Starting registers the payment (<c>/pg/v4/payment/request.json</c>) and sends the customer to
/// <c>/pg/StartPay/{authority}</c>; ZarinPal brings them back with <c>?Authority=…&amp;Status=OK|NOK</c>. Only
/// <c>OK</c> is verified (<c>/pg/v4/payment/verify.json</c> with the same amount): code 100 is paid, 101 was verified
/// already. ZarinPal gives back a payment that is never verified. Amounts are whole rials (or tomans for IRT).
/// </summary>
public sealed class ZarinPalGateway(HttpClient http, IOptions<ZarinPalOptions> options) : IPaymentGateway
{
    public const string GatewayKey = "zarinpal";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Key => GatewayKey;

    public string Name => "ZarinPal";

    public bool IsEnabled => options.Value.IsConfigured;

    public bool Supports(string currency) => currency is "IRR" or "IRT";

    public async Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (decimal.Truncate(request.Amount) != request.Amount || request.Amount <= 0)
            return GatewayStartResult.Failed("amount_not_whole");
        var settings = options.Value;
        var body = new Dictionary<string, object?>
        {
            ["merchant_id"] = settings.MerchantId,
            ["amount"] = (long)request.Amount,
            ["currency"] = request.Currency,
            ["description"] = request.Description,
            ["callback_url"] = request.ReturnUrl,
            ["metadata"] = new Dictionary<string, string?>
            {
                ["mobile"] = string.IsNullOrEmpty(request.PhoneNumber) ? null : Notifications.IranianNumbers.ToNational(request.PhoneNumber),
                ["email"] = request.Email,
                ["order_id"] = request.OrderNumber.ToString(CultureInfo.InvariantCulture),
            }.Where(m => m.Value is not null).ToDictionary(m => m.Key, m => m.Value),
        };
        using var response = await http.PostAsJsonAsync($"{settings.Address}/pg/v4/payment/request.json", body, Json, cancellationToken);
        var answer = await ReadAsync(response, cancellationToken);
        if (answer.Code == 100 && !string.IsNullOrEmpty(answer.Authority))
            return GatewayStartResult.Started(answer.Authority, PaymentRedirect.Get($"{settings.Address}/pg/StartPay/{Uri.EscapeDataString(answer.Authority)}"));
        return GatewayStartResult.Failed(answer.Failure);
    }

    public async Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var authority = request.Callback.GetValueOrDefault("Authority");
        // The customer gave up (or the bank refused): nothing to confirm, ZarinPal keeps nothing.
        if (!string.Equals(request.Callback.GetValueOrDefault("Status"), "OK", StringComparison.OrdinalIgnoreCase))
            return new GatewayVerifyResult(GatewayOutcome.Canceled, Failure: "NOK");
        // Never confirm another attempt's authority with this attempt's amount.
        if (string.IsNullOrEmpty(authority) || authority != request.Reference)
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "authority_mismatch");

        var body = new Dictionary<string, object?>
        {
            ["merchant_id"] = options.Value.MerchantId,
            ["amount"] = (long)request.Amount,
            ["authority"] = authority,
        };
        using var response = await http.PostAsJsonAsync($"{options.Value.Address}/pg/v4/payment/verify.json", body, Json, cancellationToken);
        if ((int)response.StatusCode >= 500)
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: $"http_{(int)response.StatusCode}");
        var answer = await ReadAsync(response, cancellationToken);
        return answer.Code is 100 or 101
            ? new GatewayVerifyResult(GatewayOutcome.Paid, answer.RefId, answer.CardPan)
            : new GatewayVerifyResult(GatewayOutcome.Failed, Failure: answer.Failure);
    }

    /// <summary>What ZarinPal answered: <c>data</c> on success, <c>errors</c> (code and message) otherwise; either may be an empty array.</summary>
    private sealed record Answer(int? Code, string? Authority, string? RefId, string? CardPan, string Failure);

    private static async Task<Answer> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        JsonElement root;
        try
        {
            root = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        }
        catch (JsonException)
        {
            return new Answer(null, null, null, null, $"http_{(int)response.StatusCode}");
        }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("code", out var code) && code.TryGetInt32(out var value) && value is 100 or 101)
        {
            return new Answer(value, Text(data, "authority"), Text(data, "ref_id"), Text(data, "card_pan"), value.ToString(CultureInfo.InvariantCulture));
        }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object
            && errors.TryGetProperty("code", out var error))
        {
            return new Answer(error.TryGetInt32(out var e) ? e : null, null, null, null, error.ToString());
        }
        return new Answer(null, null, null, null, $"http_{(int)response.StatusCode}");
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : null;
}
