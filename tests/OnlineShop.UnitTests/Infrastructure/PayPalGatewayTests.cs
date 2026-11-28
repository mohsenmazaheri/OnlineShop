using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Application.Payments;
using OnlineShop.Infrastructure.Payments;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class PayPalGatewayTests
{
    private static readonly Guid PaymentId = Guid.Parse("0190a1b2-0000-7000-8000-000000000004");

    /// <summary>PayPal inside the test: hands out a token, then answers the queued replies; remembers every request.</summary>
    private sealed class FakePayPal : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new();
        public List<(HttpMethod Method, string Url, string? Body, string? Auth, string? RequestId)> Calls { get; } = [];
        public int TokenCalls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (request.RequestUri!.AbsolutePath == "/v1/oauth2/token")
            {
                TokenCalls++;
                Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("client:secret")), request.Headers.Authorization!.ToString());
                return Json(HttpStatusCode.OK, """{"access_token":"A21AA-token","token_type":"Bearer","expires_in":32400}""");
            }
            Calls.Add((request.Method, request.RequestUri.ToString(), body, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("PayPal-Request-Id", out var ids) ? ids.Single() : null));
            var (status, reply) = Replies.Dequeue();
            return Json(status, reply);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static (PayPalGateway Gateway, FakePayPal PayPal, PayPalAccessTokens Tokens) Gateway(bool sandbox = true, string? webhookId = "WH-1")
    {
        var paypal = new FakePayPal();
        var tokens = new PayPalAccessTokens(new FakeTimeProvider(DateTimeOffset.UnixEpoch.AddYears(56)));
        var options = new PayPalOptions { ClientId = "client", ClientSecret = "secret", Sandbox = sandbox, WebhookId = webhookId };
        return (new PayPalGateway(new HttpClient(paypal), Options.Create(options), tokens), paypal, tokens);
    }

    private static string Order(string status = "APPROVED", string value = "125.50", string currency = "EUR", string? custom = null, string? capture = null) =>
        """{"id":"5O190127TN364715T","status":"STATUS","purchase_units":[{"reference_id":"1001","custom_id":"CUSTOM","amount":{"currency_code":"CUR","value":"VALUE"}CAPTURE}]}"""
            .Replace("STATUS", status, StringComparison.Ordinal).Replace("CUSTOM", custom ?? PaymentId.ToString(), StringComparison.Ordinal)
            .Replace("CUR", currency, StringComparison.Ordinal).Replace("VALUE", value, StringComparison.Ordinal)
            .Replace("CAPTURE", capture is null ? "" : $$""","payments":{"captures":[{"id":"3C679366HH908993F","status":"{{capture}}"}]}""", StringComparison.Ordinal);

    private static GatewayVerifyRequest Back(Dictionary<string, string> callback) => new(PaymentId, "5O190127TN364715T", 125.50m, "EUR", callback);

    [Theory]
    [InlineData(125.5, "EUR", "125.50")]
    [InlineData(1200, "JPY", "1200")]
    [InlineData(12.345, "USD", null)]
    [InlineData(12.5, "JPY", null)]
    public void Amounts_are_written_as_paypal_wants_them(double amount, string currency, string? expected) =>
        Assert.Equal(expected, PayPalGateway.Value((decimal)amount, currency));

    [Fact]
    public void Is_on_with_its_app_for_the_configured_currencies()
    {
        Assert.True(Gateway().Gateway.IsEnabled);
        Assert.True(Gateway().Gateway.Supports("GBP"));
        Assert.False(Gateway().Gateway.Supports("AMD"));
        Assert.False(new PayPalGateway(new HttpClient(), Options.Create(new PayPalOptions { ClientId = "x" }), new PayPalAccessTokens(TimeProvider.System)).IsEnabled);
        Assert.Equal(("https://api-m.paypal.com", "https://api-m.sandbox.paypal.com"), (new PayPalOptions().ApiUrl, new PayPalOptions { Sandbox = true }.ApiUrl));
        Assert.False(Gateway(webhookId: null).Gateway.WebhooksConfigured);
    }

    [Fact]
    public async Task Creates_an_order_for_this_attempt_and_sends_the_customer_to_approve_it()
    {
        var (gateway, paypal, _) = Gateway();
        paypal.Replies.Enqueue((HttpStatusCode.OK, """{"id":"5O190127TN364715T","status":"PAYER_ACTION_REQUIRED","links":[{"href":"https://api-m.sandbox.paypal.com/v2/checkout/orders/5O190127TN364715T","rel":"self"},{"href":"https://www.sandbox.paypal.com/checkoutnow?token=5O190127TN364715T","rel":"payer-action"}]}"""));

        var started = await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 125.5m, "EUR", "https://shop.example/api/v1/payments/x/return", "de", null, null, "Order 1001"));

        Assert.Equal(("5O190127TN364715T", "https://www.sandbox.paypal.com/checkoutnow?token=5O190127TN364715T"), (started.Reference, started.Redirect!.Url));
        var call = Assert.Single(paypal.Calls);
        Assert.Equal((HttpMethod.Post, "https://api-m.sandbox.paypal.com/v2/checkout/orders", "Bearer A21AA-token", $"start-{PaymentId}"),
            (call.Method, call.Url, call.Auth, call.RequestId));
        var body = JsonElement.Parse(call.Body!);
        var unit = body.GetProperty("purchase_units")[0];
        Assert.Equal(("CAPTURE", PaymentId.ToString(), "1001", "EUR", "125.50"), (body.GetProperty("intent").GetString(), unit.GetProperty("custom_id").GetString(),
            unit.GetProperty("reference_id").GetString(), unit.GetProperty("amount").GetProperty("currency_code").GetString(), unit.GetProperty("amount").GetProperty("value").GetString()));
        var context = body.GetProperty("payment_source").GetProperty("paypal").GetProperty("experience_context");
        Assert.Equal(("https://shop.example/api/v1/payments/x/return", "https://shop.example/api/v1/payments/x/return?canceled=1", "de-DE", "NO_SHIPPING"),
            (context.GetProperty("return_url").GetString(), context.GetProperty("cancel_url").GetString(), context.GetProperty("locale").GetString(),
             context.GetProperty("shipping_preference").GetString()));
    }

    [Fact]
    public async Task Keeps_its_access_token_and_reports_refusals()
    {
        var (gateway, paypal, _) = Gateway();
        paypal.Replies.Enqueue((HttpStatusCode.UnprocessableEntity, """{"name":"UNPROCESSABLE_ENTITY","details":[{"issue":"DECIMAL_PRECISION","description":"..."}]}"""));
        paypal.Replies.Enqueue((HttpStatusCode.OK, """{"id":"X","links":[]}"""));
        Assert.Equal("DECIMAL_PRECISION", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 10, "EUR", "https://x", "fa", null, null, "Order 1001"))).Failure);
        Assert.Equal("no_approval_link", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 10, "EUR", "https://x", "fa", null, null, "Order 1001"))).Failure);
        Assert.Equal(1, paypal.TokenCalls);
        Assert.Equal("amount_invalid", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 10.001m, "EUR", "https://x", "fa", null, null, "Order 1001"))).Failure);
    }

    [Fact]
    public async Task Captures_an_approved_order_of_this_attempt()
    {
        var (gateway, paypal, _) = Gateway();
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order()));
        paypal.Replies.Enqueue((HttpStatusCode.Created, Order(status: "COMPLETED", capture: "COMPLETED")));

        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Paid, "3C679366HH908993F"), await gateway.VerifyAsync(Back(new() { ["token"] = "5O190127TN364715T", ["PayerID"] = "P1" })));
        Assert.Equal((HttpMethod.Post, "https://api-m.sandbox.paypal.com/v2/checkout/orders/5O190127TN364715T/capture", $"capture-{PaymentId}"),
            (paypal.Calls[1].Method, paypal.Calls[1].Url, paypal.Calls[1].RequestId));

        // Captured before (the webhook first): paid without a second capture.
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order(status: "COMPLETED", capture: "COMPLETED")));
        Assert.Equal(GatewayOutcome.Paid, (await gateway.VerifyAsync(Back(new() { ["token"] = "5O190127TN364715T" }))).Outcome);
        // The capture answered "already captured" (two requests at once): read again.
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order()));
        paypal.Replies.Enqueue((HttpStatusCode.UnprocessableEntity, """{"name":"UNPROCESSABLE_ENTITY","details":[{"issue":"ORDER_ALREADY_CAPTURED"}]}"""));
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order(status: "COMPLETED", capture: "COMPLETED")));
        Assert.Equal(GatewayOutcome.Paid, (await gateway.VerifyAsync(Back(new() { ["token"] = "5O190127TN364715T" }))).Outcome);
    }

    [Fact]
    public async Task Never_captures_another_attempt_another_amount_or_an_unapproved_order()
    {
        var (gateway, paypal, _) = Gateway();
        Assert.Equal("order_mismatch", (await gateway.VerifyAsync(Back(new() { ["token"] = "OTHER" }))).Failure);
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order(custom: Guid.NewGuid().ToString())));
        Assert.Equal("order_mismatch", (await gateway.VerifyAsync(Back([]))).Failure);
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order(value: "1.00")));
        Assert.Equal("amount_mismatch", (await gateway.VerifyAsync(Back([]))).Failure);
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order(status: "PAYER_ACTION_REQUIRED")));
        Assert.Equal(GatewayOutcome.Canceled, (await gateway.VerifyAsync(Back(new() { ["canceled"] = "1", ["token"] = "5O190127TN364715T" }))).Outcome);
        Assert.DoesNotContain(paypal.Calls, c => c.Url.EndsWith("/capture", StringComparison.Ordinal));

        // Held by PayPal for review: undecided; denied: failed; PayPal down: undecided.
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order()));
        paypal.Replies.Enqueue((HttpStatusCode.Created, Order(status: "COMPLETED", capture: "PENDING")));
        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Unknown, Failure: "capture_pending"), await gateway.VerifyAsync(Back([])));
        paypal.Replies.Enqueue((HttpStatusCode.OK, Order()));
        paypal.Replies.Enqueue((HttpStatusCode.Created, Order(status: "COMPLETED", capture: "DECLINED")));
        Assert.Equal("capture_declined", (await gateway.VerifyAsync(Back([]))).Failure);
        paypal.Replies.Enqueue((HttpStatusCode.ServiceUnavailable, "{}"));
        Assert.Equal(GatewayOutcome.Unknown, (await gateway.VerifyAsync(Back([]))).Outcome);
    }

    [Fact]
    public async Task Checks_webhooks_with_paypal_sending_the_event_unchanged()
    {
        var (gateway, paypal, _) = Gateway();
        const string payload = """{"id":"WH-EVT-1",  "event_type":"CHECKOUT.ORDER.APPROVED","resource":{"id":"5O1"}}""";
        var headers = new Dictionary<string, string>
        {
            ["PAYPAL-TRANSMISSION-ID"] = "69cd13f0", ["PAYPAL-TRANSMISSION-TIME"] = "2026-11-29T09:00:00Z", ["PAYPAL-CERT-URL"] = "https://api.sandbox.paypal.com/v1/notifications/certs/CERT",
            ["PAYPAL-AUTH-ALGO"] = "SHA256withRSA", ["PAYPAL-TRANSMISSION-SIG"] = "lmI95Jx3Y9nhR5SJWlHVIWpg4AgFk7n9bCHSRxbrd8A9zrhdu2rMyFrmz+Zjh3s3boXB07VXCXUZy/UFzUlnGJn0wDugt7FlSvdKeIJenLRemUxYCPVoEZzg9VFNqOa48gMkvF+XTpxBeUx/kWy6B5cp7GkT2+pOowfRK7OaynuxUoKW3JcMWw272VKjLTtTAShncla7tGF+55rxyt2KNZIIqxNMJ48RDZheGU5w1npu9dZHnPgTXB9iomeVRoD8O/jhRpnKsGrDschyNdkeh81BJJMH4Ctc6lnCCquoP/GzCzz33MMsNdid7vL/NIWaCsekQpW26FpWPi/tfj8nLA==",
        };
        paypal.Replies.Enqueue((HttpStatusCode.OK, """{"verification_status":"SUCCESS"}"""));
        Assert.True(await gateway.IsSignedAsync(payload, headers.GetValueOrDefault));
        var sent = paypal.Calls[^1];
        Assert.Equal("https://api-m.sandbox.paypal.com/v1/notifications/verify-webhook-signature", sent.Url);
        // The event exactly as received (spacing included), with the webhook id.
        Assert.EndsWith($",\"webhook_event\":{payload}}}", sent.Body, StringComparison.Ordinal);
        Assert.Equal(("WH-1", "69cd13f0"), (JsonElement.Parse(sent.Body!).GetProperty("webhook_id").GetString(), JsonElement.Parse(sent.Body!).GetProperty("transmission_id").GetString()));

        paypal.Replies.Enqueue((HttpStatusCode.OK, """{"verification_status":"FAILURE"}"""));
        Assert.False(await gateway.IsSignedAsync(payload, headers.GetValueOrDefault));
        // Missing headers or a broken body are refused without asking PayPal.
        var calls = paypal.Calls.Count;
        Assert.False(await gateway.IsSignedAsync(payload, _ => null));
        Assert.False(await gateway.IsSignedAsync("not json", headers.GetValueOrDefault));
        Assert.Equal(calls, paypal.Calls.Count);
    }

    [Fact]
    public async Task Refunds_the_capture_once_per_request_id()
    {
        var (gateway, paypal, _) = Gateway();
        Assert.True(gateway.CanRefund);
        paypal.Replies.Enqueue((HttpStatusCode.Created, """{"id":"1JU08902781691411","status":"COMPLETED"}"""));
        var refund = new GatewayRefundRequest(PaymentId, "refund-x-1", "3C679366HH908993F", "5O1", 25.5m, "EUR");

        Assert.Equal(new GatewayRefundResult(RefundOutcome.Refunded, "1JU08902781691411"), await gateway.RefundAsync(refund));
        var call = paypal.Calls[^1];
        Assert.Equal(("https://api-m.sandbox.paypal.com/v2/payments/captures/3C679366HH908993F/refund", "refund-x-1"), (call.Url, call.RequestId));
        var amount = JsonElement.Parse(call.Body!).GetProperty("amount");
        Assert.Equal(("25.50", "EUR"), (amount.GetProperty("value").GetString(), amount.GetProperty("currency_code").GetString()));

        paypal.Replies.Enqueue((HttpStatusCode.Created, """{"id":"R2","status":"PENDING"}"""));
        Assert.Equal(RefundOutcome.Pending, (await gateway.RefundAsync(refund)).Outcome);
        paypal.Replies.Enqueue((HttpStatusCode.UnprocessableEntity, """{"name":"UNPROCESSABLE_ENTITY","details":[{"issue":"REFUND_AMOUNT_EXCEEDED"}]}"""));
        Assert.Equal("REFUND_AMOUNT_EXCEEDED", (await gateway.RefundAsync(refund)).Failure);
        paypal.Replies.Enqueue((HttpStatusCode.ServiceUnavailable, "{}"));
        Assert.Equal(RefundOutcome.Unknown, (await gateway.RefundAsync(refund)).Outcome);
    }

    [Fact]
    public void Reads_the_attempt_of_an_approved_order_or_a_completed_capture()
    {
        var approved = PayPalGateway.Read("""{"event_type":"CHECKOUT.ORDER.APPROVED","resource":{"id":"5O1","purchase_units":[{"custom_id":"ID"}]}}""".Replace("ID", PaymentId.ToString(), StringComparison.Ordinal))!.Value;
        Assert.Equal((PaymentId, "5O1"), (approved.PaymentId, approved.Callback["token"]));
        var captured = PayPalGateway.Read("""{"event_type":"PAYMENT.CAPTURE.COMPLETED","resource":{"id":"3C6","custom_id":"ID","supplementary_data":{"related_ids":{"order_id":"5O1"}}}}""".Replace("ID", PaymentId.ToString(), StringComparison.Ordinal))!.Value;
        Assert.Equal((PaymentId, "5O1"), (captured.PaymentId, captured.Callback["token"]));
        Assert.Null(PayPalGateway.Read("""{"event_type":"PAYMENT.CAPTURE.REFUNDED","resource":{"id":"1"}}"""));
        Assert.Null(PayPalGateway.Read("""{"event_type":"CHECKOUT.ORDER.APPROVED","resource":{"id":"5O1","purchase_units":[{"custom_id":"not-ours"}]}}"""));
        Assert.Null(PayPalGateway.Read("nope"));
    }
}
