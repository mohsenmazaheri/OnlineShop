using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Payments;

namespace OnlineShop.Infrastructure.Payments;

/// <summary>Bank Mellat's Behpardakht (section <c>Payments:Mellat</c>): on with a terminal id, user name and password.</summary>
public sealed class MellatOptions
{
    public const string SectionName = "Payments:Mellat";

    public long TerminalId { get; set; }

    public string? UserName { get; set; }

    /// <summary>A secret: environment variable or user-secrets, never in a file under Git.</summary>
    public string? Password { get; set; }

    public string ApiUrl { get; set; } = "https://bpm.shaparak.ir/pgwchannel/services/pgw";

    public string PaymentPageUrl { get; set; } = "https://bpm.shaparak.ir/pgwchannel/startpay.mellat";

    public bool IsConfigured => TerminalId > 0 && !string.IsNullOrWhiteSpace(UserName) && !string.IsNullOrWhiteSpace(Password);
}

/// <summary>
/// Behpardakht Mellat (SOAP). <c>bpPayRequest</c> answers "0,RefId"; the browser posts <c>RefId</c> to the payment
/// page; the bank posts back <c>RefId</c>, <c>ResCode</c>, <c>SaleOrderId</c>, <c>SaleReferenceId</c> and
/// <c>CardHolderPan</c>. A completed payment (ResCode 0, for this attempt) is verified (<c>bpVerifyRequest</c>: 0, or
/// 43 = verified before) and then settled (<c>bpSettleRequest</c>: 0, or 45 = settled before). A payment that is
/// verified but cannot be settled is reversed; one that is never verified goes back to the customer by itself.
/// </summary>
public sealed class MellatGateway(HttpClient http, IOptions<MellatOptions> options, TimeProvider clock) : IPaymentGateway
{
    public const string GatewayKey = "mellat";

    public string Key => GatewayKey;

    public string Name => "Bank Mellat";

    public bool IsEnabled => options.Value.IsConfigured;

    public bool Supports(string currency) => IranianBanks.Supports(currency);

    public async Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IranianBanks.Rials(request.Amount, request.Currency) is not { } rials)
            return GatewayStartResult.Failed("amount_not_whole");
        var now = IranianBanks.IranNow(clock);
        var answer = await CallAsync("bpPayRequest", cancellationToken,
            ("orderId", IranianBanks.Text(IranianBanks.OrderId(request.PaymentId))),
            ("amount", IranianBanks.Text(rials)),
            ("localDate", now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)),
            ("localTime", now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture)),
            ("additionalData", request.Description),
            ("callBackUrl", request.ReturnUrl),
            ("payerId", "0"));
        if (answer is null)
            return GatewayStartResult.Failed("unreachable");
        var parts = answer.Split(',', 2, StringSplitOptions.TrimEntries);
        if (parts[0] != "0" || parts.Length < 2 || parts[1].Length == 0)
            return GatewayStartResult.Failed(parts[0]);
        var redirect = new PaymentRedirect(options.Value.PaymentPageUrl, PaymentRedirectMethod.Post, new Dictionary<string, string> { ["RefId"] = parts[1] });
        return GatewayStartResult.Started(parts[1], redirect);
    }

    public async Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var back = request.Callback;
        var resCode = back.GetValueOrDefault("ResCode");
        // 17: the customer gave up at the bank.
        if (resCode == "17")
            return new GatewayVerifyResult(GatewayOutcome.Canceled, Failure: resCode);
        if (resCode != "0")
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: string.IsNullOrEmpty(resCode) ? "no_rescode" : resCode);
        var orderId = IranianBanks.Text(IranianBanks.OrderId(request.PaymentId));
        var saleReferenceId = back.GetValueOrDefault("SaleReferenceId");
        if (back.GetValueOrDefault("RefId") != request.Reference || back.GetValueOrDefault("SaleOrderId") != orderId || string.IsNullOrEmpty(saleReferenceId))
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "reference_mismatch");

        (string Name, string? Value)[] sale = [("orderId", orderId), ("saleOrderId", orderId), ("saleReferenceId", saleReferenceId)];
        var verified = await CallAsync("bpVerifyRequest", cancellationToken, sale);
        if (verified is null)
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: "unreachable");
        if (verified is not ("0" or "43"))
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: $"verify_{verified}");
        var settled = await CallAsync("bpSettleRequest", cancellationToken, sale);
        if (settled is null)
            return new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: "unreachable");
        if (settled is not ("0" or "45"))
        {
            // Verified but not settled: give the money back now rather than leave it to the bank.
            await CallAsync("bpReversalRequest", cancellationToken, sale);
            return new GatewayVerifyResult(GatewayOutcome.Failed, Failure: $"settle_{settled}");
        }
        return new GatewayVerifyResult(GatewayOutcome.Paid, saleReferenceId, back.GetValueOrDefault("CardHolderPan"));
    }

    /// <summary>
    /// One SOAP call with the terminal's credentials first; the text of its <c>return</c>, or null when the bank
    /// could not be reached or answered with a server error.
    /// </summary>
    private async Task<string?> CallAsync(string method, CancellationToken cancellationToken, params (string Name, string? Value)[] fields)
    {
        var settings = options.Value;
        var body = new StringBuilder()
            .Append("<soapenv:Envelope xmlns:soapenv=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:int=\"http://interfaces.core.sw.bps.com/\">")
            .Append("<soapenv:Header/><soapenv:Body>")
            .Append("<int:").Append(method).Append('>')
            .Append("<terminalId>").Append(IranianBanks.Text(settings.TerminalId)).Append("</terminalId>")
            .Append("<userName>").Append(SecurityElement.Escape(settings.UserName)).Append("</userName>")
            .Append("<userPassword>").Append(SecurityElement.Escape(settings.Password)).Append("</userPassword>");
        foreach (var (name, value) in fields)
            body.Append('<').Append(name).Append('>').Append(SecurityElement.Escape(value ?? "")).Append("</").Append(name).Append('>');
        body.Append("</int:").Append(method).Append("></soapenv:Body></soapenv:Envelope>");

        using var content = new StringContent(body.ToString(), Encoding.UTF8, "text/xml");
        using var response = await http.PostAsync(settings.ApiUrl, content, cancellationToken);
        if ((int)response.StatusCode >= 500)
            return null;
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            return XDocument.Parse(text).Descendants().FirstOrDefault(e => e.Name.LocalName == "return")?.Value.Trim() ?? "no_return";
        }
        catch (XmlException)
        {
            return $"http_{(int)response.StatusCode}";
        }
    }
}
