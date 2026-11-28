using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Application.Payments;
using OnlineShop.Infrastructure.Payments;

namespace OnlineShop.UnitTests.Infrastructure;

/// <summary>Answers each call with the next queued reply and remembers what was sent.</summary>
internal sealed class FakeBank : HttpMessageHandler
{
    public Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new();
    public List<(Uri Url, string Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls.Add((request.RequestUri!, await request.Content!.ReadAsStringAsync(cancellationToken)));
        var (status, body) = Replies.Dequeue();
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) };
    }
}

public sealed class IranianBanksTests
{
    [Theory]
    [InlineData(1_250_000, "IRR", 1_250_000L)]
    [InlineData(125_000, "IRT", 1_250_000L)]
    [InlineData(12.5, "IRT", 125L)]
    [InlineData(12.5, "IRR", null)]
    [InlineData(0, "IRR", null)]
    public void Amounts_go_to_the_bank_in_whole_rials(double amount, string currency, long? expected) =>
        Assert.Equal(expected, IranianBanks.Rials((decimal)amount, currency));

    [Fact]
    public void Each_attempt_has_its_own_fifteen_digit_order_id()
    {
        var id = Guid.CreateVersion7();
        Assert.Equal(IranianBanks.OrderId(id), IranianBanks.OrderId(id));
        Assert.NotEqual(IranianBanks.OrderId(id), IranianBanks.OrderId(Guid.CreateVersion7()));
        Assert.Equal(15, IranianBanks.Text(IranianBanks.OrderId(id)).Length);
    }

    [Fact]
    public void Banks_get_the_time_in_Iran()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 28, 21, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 11, 29, 0, 30, 0, TimeSpan.FromHours(3.5)), IranianBanks.IranNow(clock));
    }
}

public sealed class MellatGatewayTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 11, 28, 6, 30, 15, TimeSpan.Zero));

    private static (MellatGateway Gateway, FakeBank Bank) Gateway(long terminal = 1234567)
    {
        var bank = new FakeBank();
        var options = new MellatOptions { TerminalId = terminal, UserName = "shop", Password = "p<&>ss" };
        return (new MellatGateway(new HttpClient(bank), Options.Create(options), Clock), bank);
    }

    private static string Soap(string method, string value) =>
        $"""<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body><ns2:{method}Response xmlns:ns2="http://interfaces.core.sw.bps.com/"><return>{value}</return></ns2:{method}Response></soap:Body></soap:Envelope>""";

    private static readonly Guid PaymentId = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");

    private static string OrderId => IranianBanks.Text(IranianBanks.OrderId(PaymentId));

    private static GatewayVerifyRequest Back(string resCode, string? refId = "AF82041a2Bf6989c7fF9", string? saleOrderId = null, string currency = "IRR") =>
        new(PaymentId, "AF82041a2Bf6989c7fF9", 1_250_000, currency, new Dictionary<string, string?>
        {
            ["RefId"] = refId, ["ResCode"] = resCode, ["SaleOrderId"] = saleOrderId ?? OrderId, ["SaleReferenceId"] = "153000000001", ["CardHolderPan"] = "603799******1234",
        }.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value!));

    [Fact]
    public void Is_on_with_its_credentials_and_takes_rials_and_tomans()
    {
        Assert.True(Gateway().Gateway.IsEnabled);
        Assert.False(Gateway(terminal: 0).Gateway.IsEnabled);
        Assert.True(Gateway().Gateway.Supports("IRT"));
        Assert.False(Gateway().Gateway.Supports("USD"));
    }

    [Fact]
    public async Task Registers_the_payment_and_posts_the_reference_to_the_bank_page()
    {
        var (gateway, bank) = Gateway();
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpPayRequest", "0,AF82041a2Bf6989c7fF9")));

        var started = await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 125_000, "IRT", "https://shop.example/api/v1/payments/x/return", "fa", null, null, "Order 1001"));

        Assert.Equal("AF82041a2Bf6989c7fF9", started.Reference);
        Assert.Equal(("https://bpm.shaparak.ir/pgwchannel/startpay.mellat", PaymentRedirectMethod.Post, "AF82041a2Bf6989c7fF9"),
            (started.Redirect!.Url, started.Redirect.Method, started.Redirect.Fields["RefId"]));
        var (url, body) = Assert.Single(bank.Calls);
        Assert.Equal("https://bpm.shaparak.ir/pgwchannel/services/pgw", url.ToString());
        Assert.Contains("<int:bpPayRequest><terminalId>1234567</terminalId><userName>shop</userName><userPassword>p&lt;&amp;&gt;ss</userPassword>", body, StringComparison.Ordinal);
        // Tomans in rials, this attempt's order id, Iran's date and time, the return address.
        Assert.Contains($"<orderId>{OrderId}</orderId><amount>1250000</amount><localDate>20261128</localDate><localTime>100015</localTime>", body, StringComparison.Ordinal);
        Assert.Contains("<callBackUrl>https://shop.example/api/v1/payments/x/return</callBackUrl>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_why_the_bank_refused_to_start()
    {
        var (gateway, bank) = Gateway();
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpPayRequest", "421")));
        Assert.Equal("421", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 1000, "IRR", "https://x", "fa", null, null, "Order 1001"))).Failure);
        bank.Replies.Enqueue((HttpStatusCode.BadGateway, ""));
        Assert.Equal("unreachable", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 1000, "IRR", "https://x", "fa", null, null, "Order 1001"))).Failure);
        Assert.Equal("amount_not_whole", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 10.5m, "IRR", "https://x", "fa", null, null, "Order 1001"))).Failure);
        Assert.Equal(2, bank.Calls.Count);
    }

    [Fact]
    public async Task Verifies_and_settles_only_a_completed_payment_of_this_attempt()
    {
        var (gateway, bank) = Gateway();
        Assert.Equal(GatewayOutcome.Canceled, (await gateway.VerifyAsync(Back("17"))).Outcome);
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "412"), await gateway.VerifyAsync(Back("412")));
        Assert.Equal("reference_mismatch", (await gateway.VerifyAsync(Back("0", refId: "other"))).Failure);
        Assert.Equal("reference_mismatch", (await gateway.VerifyAsync(Back("0", saleOrderId: "1"))).Failure);
        Assert.Empty(bank.Calls);

        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpVerifyRequest", "0")));
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpSettleRequest", "0")));
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Paid, "153000000001", "603799******1234"), await gateway.VerifyAsync(Back("0")));
        Assert.Contains($"<int:bpVerifyRequest>", bank.Calls[0].Body, StringComparison.Ordinal);
        Assert.Contains($"<orderId>{OrderId}</orderId><saleOrderId>{OrderId}</saleOrderId><saleReferenceId>153000000001</saleReferenceId>", bank.Calls[0].Body, StringComparison.Ordinal);
        Assert.Contains("<int:bpSettleRequest>", bank.Calls[1].Body, StringComparison.Ordinal);

        // Verified and settled before (the first answer was lost): still paid.
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpVerifyRequest", "43")));
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpSettleRequest", "45")));
        Assert.Equal(GatewayOutcome.Paid, (await gateway.VerifyAsync(Back("0"))).Outcome);
    }

    [Fact]
    public async Task Gives_back_a_payment_it_cannot_settle_and_asks_again_when_the_bank_is_down()
    {
        var (gateway, bank) = Gateway();
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpVerifyRequest", "0")));
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpSettleRequest", "48")));
        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpReversalRequest", "0")));
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "settle_48"), await gateway.VerifyAsync(Back("0")));
        Assert.Contains("<int:bpReversalRequest>", bank.Calls[2].Body, StringComparison.Ordinal);

        bank.Replies.Enqueue((HttpStatusCode.OK, Soap("bpVerifyRequest", "415")));
        Assert.Equal("verify_415", (await gateway.VerifyAsync(Back("0"))).Failure);

        bank.Replies.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
        Assert.Equal(GatewayOutcome.Unknown, (await gateway.VerifyAsync(Back("0"))).Outcome);
    }
}

public sealed class SadadGatewayTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 11, 28, 6, 30, 15, TimeSpan.Zero));

    // A test-only key (24 bytes), not a real terminal's.
    private static readonly string Key = Convert.ToBase64String(Encoding.ASCII.GetBytes("test-terminal-key-24byte"));

    private static readonly Guid PaymentId = Guid.Parse("0190a1b2-0000-7000-8000-000000000002");

    private static long OrderId => IranianBanks.OrderId(PaymentId);

    private static (SadadGateway Gateway, FakeBank Bank) Gateway(string? key = null)
    {
        var bank = new FakeBank();
        var options = new SadadOptions { MerchantId = "000000140212149", TerminalId = "24000615", TerminalKey = key ?? Key };
        return (new SadadGateway(new HttpClient(bank), Options.Create(options), Clock), bank);
    }

    private static string Decrypt(string signed)
    {
#pragma warning disable CA5350, CA5358 // checking the bank's required signature
        using var cipher = TripleDES.Create();
        cipher.Key = Convert.FromBase64String(Key);
        return Encoding.UTF8.GetString(cipher.DecryptEcb(Convert.FromBase64String(signed), PaddingMode.PKCS7));
#pragma warning restore CA5350, CA5358
    }

    private static GatewayVerifyRequest Back(string resCode, string token = "TOKEN-1", string? orderId = null) =>
        new(PaymentId, "TOKEN-1", 1_250_000, "IRR", new Dictionary<string, string> { ["ResCode"] = resCode, ["Token"] = token, ["OrderId"] = orderId ?? IranianBanks.Text(OrderId) });

    [Fact]
    public void Is_on_with_its_three_settings()
    {
        Assert.True(Gateway().Gateway.IsEnabled);
        Assert.False(new SadadGateway(new HttpClient(), Options.Create(new SadadOptions { MerchantId = "1", TerminalId = "2" }), Clock).IsEnabled);
        Assert.True(Gateway().Gateway.Supports("IRR"));
    }

    [Fact]
    public async Task Signs_the_request_and_sends_the_customer_with_the_token()
    {
        var (gateway, bank) = Gateway();
        bank.Replies.Enqueue((HttpStatusCode.OK, """{"ResCode":"0","Token":"TOKEN-1","Description":"عملیات با موفقیت انجام شد"}"""));

        var started = await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 1_250_000, "IRR", "https://shop.example/api/v1/payments/x/return", "fa", null, null, "Order 1001"));

        Assert.Equal(("TOKEN-1", "https://sadad.shaparak.ir/VPG/Purchase?token=TOKEN-1"), (started.Reference, started.Redirect!.Url));
        var (url, raw) = Assert.Single(bank.Calls);
        Assert.Equal("https://sadad.shaparak.ir/VPG/api/v0/Request/PaymentRequest", url.ToString());
        var body = JsonElement.Parse(raw);
        Assert.Equal(("24000615", "000000140212149", 1_250_000L, IranianBanks.Text(OrderId), "2026-11-28T10:00:15"),
            (body.GetProperty("TerminalId").GetString(), body.GetProperty("MerchantId").GetString(), body.GetProperty("Amount").GetInt64(),
             body.GetProperty(nameof(OrderId)).GetString(), body.GetProperty("LocalDateTime").GetString()));
        Assert.Equal($"24000615;{OrderId};1250000", Decrypt(body.GetProperty("SignData").GetString()!));
        Assert.Equal("https://shop.example/api/v1/payments/x/return", body.GetProperty("ReturnUrl").GetString());

        bank.Replies.Enqueue((HttpStatusCode.OK, """{"ResCode":1011,"Description":"duplicate"}"""));
        Assert.Equal("1011", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 1000, "IRR", "https://x", "fa", null, null, "Order 1001"))).Failure);
    }

    [Fact]
    public async Task Verifies_only_this_attempts_token_and_checks_the_amount()
    {
        var (gateway, bank) = Gateway();
        Assert.Equal("-1", (await gateway.VerifyAsync(Back("-1"))).Failure);
        Assert.Equal("reference_mismatch", (await gateway.VerifyAsync(Back("0", token: "OTHER"))).Failure);
        Assert.Equal("reference_mismatch", (await gateway.VerifyAsync(Back("0", orderId: "1"))).Failure);
        Assert.Empty(bank.Calls);

        bank.Replies.Enqueue((HttpStatusCode.OK, $$"""{"ResCode":0,"Amount":"1250000","Description":"ok","RetrivalRefNo":"735000000001","SystemTraceNo":"123456","OrderId":{{OrderId}}}"""));
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Paid, "735000000001"), await gateway.VerifyAsync(Back("0")));
        var body = JsonElement.Parse(bank.Calls[0].Body);
        Assert.Equal(("https://sadad.shaparak.ir/VPG/api/v0/Advice/Verify", "TOKEN-1", "TOKEN-1"),
            (bank.Calls[0].Url.ToString(), body.GetProperty("token").GetString(), Decrypt(body.GetProperty("SignData").GetString()!)));

        // The bank reports another amount: not paid.
        bank.Replies.Enqueue((HttpStatusCode.OK, """{"ResCode":0,"Amount":1000,"RetrivalRefNo":"1"}"""));
        Assert.Equal("amount_mismatch", (await gateway.VerifyAsync(Back("0"))).Failure);
        bank.Replies.Enqueue((HttpStatusCode.OK, """{"ResCode":101,"Description":"timeout"}"""));
        Assert.Equal("101", (await gateway.VerifyAsync(Back("0"))).Failure);
        bank.Replies.Enqueue((HttpStatusCode.GatewayTimeout, ""));
        Assert.Equal(GatewayOutcome.Unknown, (await gateway.VerifyAsync(Back("0"))).Outcome);
    }
}
