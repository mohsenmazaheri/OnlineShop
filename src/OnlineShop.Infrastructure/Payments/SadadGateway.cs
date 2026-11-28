using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Payments;

namespace OnlineShop.Infrastructure.Payments;

/// <summary>Sadad, Bank Melli's gateway (section <c>Payments:Sadad</c>): on with the merchant id, terminal id and terminal key.</summary>
public sealed class SadadOptions
{
    public const string SectionName = "Payments:Sadad";

    public string? MerchantId { get; set; }

    public string? TerminalId { get; set; }

    /// <summary>The terminal key (base64) the bank gave: a secret (environment variable or user-secrets).</summary>
    public string? TerminalKey { get; set; }

    public string RequestUrl { get; set; } = "https://sadad.shaparak.ir/VPG/api/v0/Request/PaymentRequest";

    public string VerifyUrl { get; set; } = "https://sadad.shaparak.ir/VPG/api/v0/Advice/Verify";

    public string PaymentPageUrl { get; set; } = "https://sadad.shaparak.ir/VPG/Purchase";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(MerchantId) && !string.IsNullOrWhiteSpace(TerminalId) && !string.IsNullOrWhiteSpace(TerminalKey);
}

/// <summary>
/// Sadad (REST). The request is signed (<c>SignData</c>: "TerminalId;OrderId;Amount" encrypted with the terminal key,
/// as the bank requires) and answers a token; the customer goes to <c>Purchase?token=</c>; the bank posts back
/// <c>ResCode</c>, <c>Token</c> and <c>OrderId</c>. A completed payment for this attempt is verified with the signed
/// token: ResCode 0 with the same amount and order id is paid. One that is never verified goes back to the customer.
/// </summary>
public sealed class SadadGateway(HttpClient http, IOptions<SadadOptions> options, TimeProvider clock) : IPaymentGateway
{
    public const string GatewayKey = "sadad";

    /// <summary>Field names exactly as the bank documents them (no camel-casing).</summary>
    private static readonly JsonSerializerOptions Json = new();

    public string Key => GatewayKey;

    public string Name => "Sadad";

    public bool IsEnabled => options.Value.IsConfigured;

    public bool Supports(string currency) => IranianBanks.Supports(currency);

    public async Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IranianBanks.Rials(request.Amount, request.Currency) is not { } rials)
            return GatewayStartResult.Failed("amount_not_whole");
        var settings = options.Value;
        var orderId = IranianBanks.OrderId(request.PaymentId);
        var body = new Dictionary<string, object?>
        {
            ["TerminalId"] = settings.TerminalId,
            ["MerchantId"] = settings.MerchantId,
            ["Amount"] = rials,
            ["SignData"] = Sign(settings.TerminalKey!, $"{settings.TerminalId};{IranianBanks.Text(orderId)};{IranianBanks.Text(rials)}"),
            ["ReturnUrl"] = request.ReturnUrl,
            ["LocalDateTime"] = IranianBanks.IranNow(clock).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            ["OrderId"] = IranianBanks.Text(orderId),
        };
        using var response = await http.PostAsJsonAsync(settings.RequestUrl, body, Json, cancellationToken);
        if ((int)response.StatusCode >= 500)
            return GatewayStartResult.Failed($"http_{(int)response.StatusCode}");
        var answer = await ReadAsync(response, cancellationToken);
        var token = Text(answer, "Token");
        return Code(answer) == 0 && !string.IsNullOrEmpty(token)
            ? GatewayStartResult.Started(token, PaymentRedirect.Get($"{settings.PaymentPageUrl}?token={Uri.EscapeDataString(token)}"))
            : GatewayStartResult.Failed(Code(answer)?.ToString(CultureInfo.InvariantCulture) ?? $"http_{(int)response.StatusCode}");
    }

    public async Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var back = request.Callback;
        var resCode = back.GetValueOrDefault("ResCode");
        if (resCode != "0")
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: string.IsNullOrEmpty(resCode) ? "no_rescode" : resCode);
        var orderId = IranianBanks.OrderId(request.PaymentId);
        var token = back.GetValueOrDefault("Token");
        // The order id comes through the browser; the token is what the bank verifies, so both must be this attempt's.
        if (string.IsNullOrEmpty(token) || token != request.Reference || back.GetValueOrDefault("OrderId") != IranianBanks.Text(orderId))
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "reference_mismatch");

        var settings = options.Value;
        var verify = new Dictionary<string, string> { ["token"] = token, ["SignData"] = Sign(settings.TerminalKey!, token) };
        using var response = await http.PostAsJsonAsync(settings.VerifyUrl, verify, Json, cancellationToken);
        if ((int)response.StatusCode >= 500)
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: $"http_{(int)response.StatusCode}");
        var answer = await ReadAsync(response, cancellationToken);
        if (Code(answer) is not 0)
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: Code(answer)?.ToString(CultureInfo.InvariantCulture) ?? $"http_{(int)response.StatusCode}");
        // The bank's amount and order id, when it sends them, must be this attempt's.
        var rials = IranianBanks.Rials(request.Amount, request.Currency);
        if ((Number(answer, "Amount") is { } amount && amount > 0 && amount != rials) || (Number(answer, "OrderId") is { } paidOrder && paidOrder > 0 && paidOrder != orderId))
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "amount_mismatch");
        return new GatewayVerifyResult(GatewayOutcome.Paid, Text(answer, "RetrivalRefNo") ?? Text(answer, "SystemTraceNo"));
    }

    /// <summary>
    /// Sadad's signature: the text encrypted with the terminal key by Triple DES (ECB, PKCS7), base64. The bank's
    /// protocol fixes this cipher; it signs the request, it does not protect stored data.
    /// </summary>
    internal static string Sign(string terminalKey, string data)
    {
        // The bank's protocol fixes Triple DES in ECB mode for this signature.
#pragma warning disable CA5350, CA5358
        using var cipher = TripleDES.Create();
        cipher.Key = Convert.FromBase64String(terminalKey);
        var bytes = cipher.EncryptEcb(Encoding.UTF8.GetBytes(data), PaddingMode.PKCS7);
#pragma warning restore CA5350, CA5358
        return Convert.ToBase64String(bytes);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private static JsonElement? Field(JsonElement answer, string name)
    {
        if (answer.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var property in answer.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }
        return null;
    }

    private static int? Code(JsonElement answer) => Number(answer, "ResCode") is { } code && code is >= int.MinValue and <= int.MaxValue ? (int)code : null;

    /// <summary>A number the bank may send as a JSON number or as text.</summary>
    private static long? Number(JsonElement answer, string name)
    {
        if (Field(answer, name) is not { } value)
            return null;
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetInt64(out var number) ? number : null;
        return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static string? Text(JsonElement answer, string name) =>
        Field(answer, name) is { ValueKind: JsonValueKind.String or JsonValueKind.Number } value ? value.ToString() : null;
}
