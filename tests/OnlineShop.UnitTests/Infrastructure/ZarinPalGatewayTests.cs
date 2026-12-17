using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Payments;
using OnlineShop.Infrastructure.Payments;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class ZarinPalGatewayTests
{
    private const string Merchant = "1344b5d4-0048-11e8-94db-005056a205be";

    /// <summary>Answers each call with the next queued reply and remembers what was sent.</summary>
    private sealed class FakeZarinPal : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new();
        public List<(Uri Url, JsonElement Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var text = await request.Content!.ReadAsStringAsync(cancellationToken);
            Calls.Add((request.RequestUri!, JsonElement.Parse(text)));
            var (status, body) = Replies.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static (ZarinPalGateway Gateway, FakeZarinPal Server) Gateway(bool sandbox = false, string? merchant = Merchant)
    {
        var server = new FakeZarinPal();
        return (new ZarinPalGateway(new HttpClient(server), Options.Create(new ZarinPalOptions { MerchantId = merchant, Sandbox = sandbox })), server);
    }

    private static GatewayStartRequest Start(decimal amount = 1_250_000, string currency = "IRR") =>
        new(Guid.NewGuid(), 1001, amount, currency, "https://shop.example/api/v1/payments/x/return", "fa", "sara@example.com", "+989121234567", "Order 1001");

    private static GatewayVerifyRequest Back(string status, string? authority = "A0000000000000000000000000000wwOGYpd", decimal amount = 1_250_000) =>
        new(Guid.NewGuid(), "A0000000000000000000000000000wwOGYpd", amount, "IRR",
            authority is null ? new Dictionary<string, string> { ["Status"] = status } : new Dictionary<string, string> { ["Authority"] = authority, ["Status"] = status });

    [Fact]
    public void Is_on_with_a_merchant_id_and_takes_rials_and_tomans()
    {
        Assert.True(Gateway().Gateway.IsEnabled);
        Assert.False(Gateway(merchant: null).Gateway.IsEnabled);
        Assert.True(Gateway().Gateway.Supports("IRR") && Gateway().Gateway.Supports("IRT"));
        Assert.False(Gateway().Gateway.Supports("EUR"));

        var wrong = new ZarinPalOptions { MerchantId = "short" };
        Assert.False(Validator.TryValidateObject(wrong, new ValidationContext(wrong), [], validateAllProperties: true));
        var right = new ZarinPalOptions { MerchantId = Merchant };
        Assert.True(Validator.TryValidateObject(right, new ValidationContext(right), [], validateAllProperties: true));

        // An unset merchant id arrives from docker compose as an empty string: ZarinPal is off, the API still starts.
        var off = new ZarinPalOptions { MerchantId = "" };
        Assert.True(Validator.TryValidateObject(off, new ValidationContext(off), [], validateAllProperties: true));
        Assert.False(Gateway(merchant: "").Gateway.IsEnabled);
    }

    [Fact]
    public async Task Starts_the_payment_and_sends_the_customer_to_its_page()
    {
        var (gateway, server) = Gateway();
        server.Replies.Enqueue((HttpStatusCode.OK, """{"data":{"code":100,"message":"Success","authority":"A0000000000000000000000000000wwOGYpd","fee_type":"Merchant","fee":100},"errors":[]}"""));

        var started = await gateway.StartAsync(Start());

        Assert.Equal("A0000000000000000000000000000wwOGYpd", started.Reference);
        Assert.Equal("https://payment.zarinpal.com/pg/StartPay/A0000000000000000000000000000wwOGYpd", started.Redirect!.Url);
        Assert.Equal(PaymentRedirectMethod.Get, started.Redirect.Method);
        var (url, body) = Assert.Single(server.Calls);
        Assert.Equal("https://payment.zarinpal.com/pg/v4/payment/request.json", url.ToString());
        Assert.Equal((Merchant, 1_250_000L, "IRR", "Order 1001"), (body.GetProperty("merchant_id").GetString(), body.GetProperty("amount").GetInt64(),
            body.GetProperty("currency").GetString(), body.GetProperty("description").GetString()));
        Assert.Equal("https://shop.example/api/v1/payments/x/return", body.GetProperty("callback_url").GetString());
        // Iranian national phone form for ZarinPal's page.
        Assert.Equal(("09121234567", "sara@example.com", "1001"), (body.GetProperty("metadata").GetProperty("mobile").GetString(),
            body.GetProperty("metadata").GetProperty("email").GetString(), body.GetProperty("metadata").GetProperty("order_id").GetString()));
    }

    [Fact]
    public async Task Uses_the_sandbox_and_reports_why_it_could_not_start()
    {
        var (gateway, server) = Gateway(sandbox: true);
        server.Replies.Enqueue((HttpStatusCode.OK, """{"data":{"code":100,"authority":"S1"},"errors":[]}"""));
        Assert.Equal("https://sandbox.zarinpal.com/pg/StartPay/S1", (await gateway.StartAsync(Start(currency: "IRT"))).Redirect!.Url);
        Assert.Equal(("https://sandbox.zarinpal.com/pg/v4/payment/request.json", "IRT"), (server.Calls[0].Url.ToString(), server.Calls[0].Body.GetProperty("currency").GetString()));

        server.Replies.Enqueue((HttpStatusCode.UnprocessableEntity, """{"data":[],"errors":{"code":-9,"message":"The input params invalid, validation error.","validations":[]}}"""));
        Assert.Equal("-9", (await gateway.StartAsync(Start())).Failure);
        server.Replies.Enqueue((HttpStatusCode.BadGateway, "<html>down</html>"));
        Assert.Equal("http_502", (await gateway.StartAsync(Start())).Failure);

        // ZarinPal takes whole units only: nothing is sent.
        Assert.Equal("amount_not_whole", (await gateway.StartAsync(Start(amount: 10.5m))).Failure);
        Assert.Equal(3, server.Calls.Count);
    }

    [Fact]
    public async Task Confirms_only_a_payment_the_customer_completed_for_this_attempt()
    {
        var (gateway, server) = Gateway();

        Assert.Equal(GatewayOutcome.Canceled, (await gateway.VerifyAsync(Back("NOK"))).Outcome);
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "authority_mismatch"), await gateway.VerifyAsync(Back("OK", "A-other")));
        Assert.Equal(GatewayOutcome.Failed, (await gateway.VerifyAsync(Back("OK", authority: null))).Outcome);
        Assert.Empty(server.Calls);

        server.Replies.Enqueue((HttpStatusCode.OK, """{"data":{"code":100,"message":"Paid","card_hash":"1EBE3EBEBE35C7EC0F8D6EE4F2F859107A87822CA179BC9528767EA7B5489B69","card_pan":"502229******5995","ref_id":201,"fee_type":"Merchant","fee":0},"errors":[]}"""));
        var paid = await gateway.VerifyAsync(Back("OK"));
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Paid, "201", "502229******5995"), paid);
        var (url, body) = Assert.Single(server.Calls);
        Assert.Equal("https://payment.zarinpal.com/pg/v4/payment/verify.json", url.ToString());
        Assert.Equal((Merchant, 1_250_000L, "A0000000000000000000000000000wwOGYpd"),
            (body.GetProperty("merchant_id").GetString(), body.GetProperty("amount").GetInt64(), body.GetProperty("authority").GetString()));

        // Verified before (a second call): still paid.
        server.Replies.Enqueue((HttpStatusCode.OK, """{"data":{"code":101,"message":"Verified","ref_id":201,"card_pan":"502229******5995"},"errors":[]}"""));
        Assert.Equal(GatewayOutcome.Paid, (await gateway.VerifyAsync(Back("OK"))).Outcome);

        server.Replies.Enqueue((HttpStatusCode.UnprocessableEntity, """{"data":[],"errors":{"code":-51,"message":"Session is not valid, session is not active paid try.","validations":[]}}"""));
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "-51"), await gateway.VerifyAsync(Back("OK")));

        // ZarinPal itself is down: undecided, asked again later.
        server.Replies.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
        Assert.Equal(GatewayOutcome.Unknown, (await gateway.VerifyAsync(Back("OK"))).Outcome);
    }
}
