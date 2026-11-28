using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Application.Payments;
using OnlineShop.Infrastructure.Payments;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class StripeGatewayTests
{
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));
    private static readonly Guid PaymentId = Guid.Parse("0190a1b2-0000-7000-8000-000000000003");

    // A made-up test-mode key for the stub; never a real account's.
    private const string SecretKey = "sk_test_stub";

    private static (StripeGateway Gateway, RecordingStripe Stripe) Gateway(string? key = SecretKey, string currencies = "EUR,USD,JPY")
    {
        var stripe = new RecordingStripe();
        return (new StripeGateway(new HttpClient(stripe), Options.Create(new StripeOptions { SecretKey = key, Currencies = currencies }), Clock), stripe);
    }

    /// <summary>Answers with the queued replies and remembers each request with its headers.</summary>
    private sealed class RecordingStripe : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Body)> Replies { get; } = new();
        public List<(HttpMethod Method, string Url, string? Body, string? Auth, string? Idempotency)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request.Method, request.RequestUri!.ToString(), body, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null));
            var (status, reply) = Replies.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }
    }

    private static string Session(string status = "complete", string intentStatus = "requires_capture", long amount = 12_550, string currency = "eur", string? reference = null) =>
        """
        {"id":"cs_test_1","object":"checkout.session","client_reference_id":"REF","status":"STATUS","payment_status":"unpaid",
         "payment_intent":{"id":"pi_1","status":"INTENT","amount":AMOUNT,"currency":"CUR",
           "latest_charge":{"id":"ch_1","payment_method_details":{"card":{"brand":"visa","last4":"4242"}}}}}
        """.Replace("REF", reference ?? PaymentId.ToString(), StringComparison.Ordinal).Replace("STATUS", status, StringComparison.Ordinal)
            .Replace("INTENT", intentStatus, StringComparison.Ordinal).Replace("AMOUNT", amount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("CUR", currency, StringComparison.Ordinal);

    private static GatewayVerifyRequest Back(Dictionary<string, string> callback, decimal amount = 125.50m) => new(PaymentId, "cs_test_1", amount, "EUR", callback);

    [Theory]
    [InlineData(125.50, "EUR", 12_550L)]
    [InlineData(1200, "JPY", 1_200L)]
    [InlineData(12.345, "KWD", 12_345L)]
    [InlineData(10.005, "EUR", null)]
    [InlineData(0, "USD", null)]
    public void Amounts_go_in_the_smallest_unit_of_the_currency(double amount, string currency, long? expected) =>
        Assert.Equal(expected, StripeGateway.MinorUnits((decimal)amount, currency));

    [Fact]
    public void Is_on_with_a_secret_key_for_the_configured_currencies_never_rials()
    {
        Assert.True(Gateway().Gateway.IsEnabled);
        Assert.False(Gateway(key: null).Gateway.IsEnabled);
        Assert.True(Gateway().Gateway.Supports("USD"));
        Assert.False(Gateway().Gateway.Supports("IRR"));
        Assert.Equal(["EUR", "USD", "AMD", "GBP", "CHF", "AED"], new StripeOptions().CurrencySet);
    }

    [Fact]
    public async Task Creates_a_checkout_session_that_only_authorizes_the_amount()
    {
        var (gateway, stripe) = Gateway();
        stripe.Replies.Enqueue((HttpStatusCode.OK, """{"id":"cs_test_1","url":"https://checkout.stripe.com/c/pay/cs_test_1"}"""));

        var started = await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 125.50m, "EUR", "https://shop.example/api/v1/payments/x/return", "de", "sara@example.com", null, "Order 1001"));

        Assert.Equal(("cs_test_1", "https://checkout.stripe.com/c/pay/cs_test_1"), (started.Reference, started.Redirect!.Url));
        var call = Assert.Single(stripe.Calls);
        Assert.Equal((HttpMethod.Post, "https://api.stripe.com/v1/checkout/sessions", "Bearer sk_test_stub", $"start-{PaymentId}"), (call.Method, call.Url, call.Auth, call.Idempotency));
        var form = call.Body!.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
        Assert.Equal("manual", form["payment_intent_data[capture_method]"]);
        Assert.Equal(("eur", "12550", "Order 1001", "1"), (form["line_items[0][price_data][currency]"], form["line_items[0][price_data][unit_amount]"],
            form["line_items[0][price_data][product_data][name]"], form["line_items[0][quantity]"]));
        Assert.Equal((PaymentId.ToString(), "de", "sara@example.com"), (form["client_reference_id"], form["locale"], form["customer_email"]));
        Assert.Equal("https://shop.example/api/v1/payments/x/return?session_id={CHECKOUT_SESSION_ID}", form["success_url"]);
        Assert.Equal("https://shop.example/api/v1/payments/x/return?canceled=1", form["cancel_url"]);
        Assert.Equal(Clock.GetUtcNow().AddMinutes(31).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), form["expires_at"]);
    }

    [Fact]
    public async Task Reports_why_stripe_refused_to_start()
    {
        var (gateway, stripe) = Gateway();
        stripe.Replies.Enqueue((HttpStatusCode.BadRequest, """{"error":{"type":"invalid_request_error","code":"amount_too_small","message":"Amount must be at least €0.50"}}"""));
        Assert.Equal("amount_too_small", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 0.1m, "EUR", "https://x", "fa", null, null, "Order 1001"))).Failure);
        Assert.Equal("amount_invalid", (await gateway.StartAsync(new GatewayStartRequest(PaymentId, 1001, 0.001m, "EUR", "https://x", "fa", null, null, "Order 1001"))).Failure);
        Assert.Single(stripe.Calls);
    }

    [Fact]
    public async Task Captures_an_authorized_payment_of_this_attempt()
    {
        var (gateway, stripe) = Gateway();
        stripe.Replies.Enqueue((HttpStatusCode.OK, Session()));
        stripe.Replies.Enqueue((HttpStatusCode.OK, """{"id":"pi_1","status":"succeeded"}"""));

        var paid = await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_test_1" }));

        Assert.Equal(new GatewayVerifyResult(GatewayOutcome.Paid, "pi_1", "visa •••• 4242"), paid);
        Assert.Equal("https://api.stripe.com/v1/checkout/sessions/cs_test_1?expand[]=payment_intent&expand[]=payment_intent.latest_charge", stripe.Calls[0].Url);
        Assert.Equal((HttpMethod.Post, "https://api.stripe.com/v1/payment_intents/pi_1/capture", $"capture-{PaymentId}"), (stripe.Calls[1].Method, stripe.Calls[1].Url, stripe.Calls[1].Idempotency));

        // Captured before (the webhook was first): paid, nothing captured twice.
        stripe.Replies.Enqueue((HttpStatusCode.OK, Session(intentStatus: "succeeded")));
        Assert.Equal(GatewayOutcome.Paid, (await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_test_1" }))).Outcome);
        Assert.Equal(3, stripe.Calls.Count);
    }

    [Fact]
    public async Task Never_captures_another_attempt_a_different_amount_or_an_open_session()
    {
        var (gateway, stripe) = Gateway();
        Assert.Equal("session_mismatch", (await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_other" }))).Failure);
        Assert.Empty(stripe.Calls);

        stripe.Replies.Enqueue((HttpStatusCode.OK, Session(reference: Guid.NewGuid().ToString())));
        Assert.Equal("session_mismatch", (await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_test_1" }))).Failure);
        stripe.Replies.Enqueue((HttpStatusCode.OK, Session(amount: 100)));
        Assert.Equal("amount_mismatch", (await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_test_1" }))).Failure);
        // Back to the shop without paying: the session is still open.
        stripe.Replies.Enqueue((HttpStatusCode.OK, Session(status: "open")));
        Assert.Equal(GatewayOutcome.Canceled, (await gateway.VerifyAsync(Back(new() { ["canceled"] = "1" }))).Outcome);
        stripe.Replies.Enqueue((HttpStatusCode.OK, Session(status: "expired")));
        Assert.Equal(GatewayOutcome.Canceled, (await gateway.VerifyAsync(Back(new() { ["canceled"] = "1" }))).Outcome);
        // "Canceled" in the address does not undo a payment that went through.
        stripe.Replies.Enqueue((HttpStatusCode.OK, Session()));
        stripe.Replies.Enqueue((HttpStatusCode.OK, """{"id":"pi_1","status":"succeeded"}"""));
        Assert.Equal(GatewayOutcome.Paid, (await gateway.VerifyAsync(Back(new() { ["canceled"] = "1" }))).Outcome);
        // No capture in any refused case.
        Assert.Single(stripe.Calls, c => c.Url.EndsWith("/capture", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Asks_again_later_when_stripe_cannot_answer_and_fails_a_refused_capture()
    {
        var (gateway, stripe) = Gateway();
        stripe.Replies.Enqueue((HttpStatusCode.TooManyRequests, """{"error":{"type":"rate_limit_error"}}"""));
        Assert.Equal(GatewayOutcome.Unknown, (await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_test_1" }))).Outcome);

        stripe.Replies.Enqueue((HttpStatusCode.OK, Session()));
        stripe.Replies.Enqueue((HttpStatusCode.InternalServerError, "{}"));
        Assert.Equal(GatewayOutcome.Unknown, (await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_test_1" }))).Outcome);

        stripe.Replies.Enqueue((HttpStatusCode.OK, Session()));
        stripe.Replies.Enqueue((HttpStatusCode.BadRequest, """{"error":{"type":"invalid_request_error","code":"payment_intent_unexpected_state"}}"""));
        Assert.Equal("payment_intent_unexpected_state", (await gateway.VerifyAsync(Back(new() { ["session_id"] = "cs_test_1" }))).Failure);
    }
}

public sealed class StripeRefundTests
{
    private static readonly Guid PaymentId = Guid.Parse("0190a1b2-0000-7000-8000-000000000003");

    private sealed class OneReply(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public (string Url, string? Body, string? Idempotency)? Call { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Call = (request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(cancellationToken),
                request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<(GatewayRefundResult Result, OneReply Stripe)> RefundAsync(HttpStatusCode status, string body, decimal amount = 25.5m)
    {
        var stripe = new OneReply(status, body);
        var gateway = new StripeGateway(new HttpClient(stripe), Options.Create(new StripeOptions { SecretKey = "sk_test_stub" }), TimeProvider.System);
        Assert.True(gateway.CanRefund);
        return (await gateway.RefundAsync(new GatewayRefundRequest(PaymentId, "refund-x-1", "pi_1", "cs_test_1", amount, "EUR")), stripe);
    }

    [Fact]
    public async Task Refunds_the_payment_intent_once_per_key()
    {
        var (result, stripe) = await RefundAsync(HttpStatusCode.OK, """{"id":"re_1","status":"succeeded"}""");
        Assert.Equal(new GatewayRefundResult(RefundOutcome.Refunded, "re_1"), result);
        Assert.Equal(("https://api.stripe.com/v1/refunds", "refund-x-1"), (stripe.Call!.Value.Url, stripe.Call.Value.Idempotency));
        Assert.Contains("payment_intent=pi_1&amount=2550", stripe.Call.Value.Body, StringComparison.Ordinal);

        Assert.Equal(RefundOutcome.Pending, (await RefundAsync(HttpStatusCode.OK, """{"id":"re_2","status":"pending"}""")).Result.Outcome);
        Assert.Equal("charge_already_refunded", (await RefundAsync(HttpStatusCode.BadRequest, """{"error":{"code":"charge_already_refunded"}}""")).Result.Failure);
        Assert.Equal(RefundOutcome.Unknown, (await RefundAsync(HttpStatusCode.BadGateway, "")).Result.Outcome);
        Assert.Equal("amount_invalid", (await RefundAsync(HttpStatusCode.OK, "{}", amount: 0.001m)).Result.Failure);
    }
}

public sealed class StripeWebhookTests
{
    // A made-up signing secret for the test; never a real endpoint's.
    private const string Secret = "whsec_test_stub";
    private static readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 11, 29, 9, 0, 0, TimeSpan.Zero));

    private static StripeWebhook Webhook(string? secret = Secret) => new(Options.Create(new StripeOptions { WebhookSecret = secret }), Clock);

    internal static string Signature(string payload, DateTimeOffset at, string secret = Secret)
    {
        var t = at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{payload}"));
        return $"t={t},v1={Convert.ToHexStringLower(mac)}";
    }

    [Fact]
    public void Accepts_only_a_fresh_signature_made_with_the_secret()
    {
        const string payload = """{"type":"checkout.session.completed"}""";
        var now = Clock.GetUtcNow();
        Assert.True(Webhook().IsSigned(payload, Signature(payload, now)));
        // Stripe may send several signatures (a rolled secret): one matching is enough.
        Assert.True(Webhook().IsSigned(payload, $"{Signature(payload, now, "whsec_old")},v1={Signature(payload, now).Split("v1=")[1]}"));
        Assert.False(Webhook().IsSigned(payload, Signature(payload, now, "whsec_other")));
        Assert.False(Webhook().IsSigned(payload + " ", Signature(payload, now)));
        Assert.False(Webhook().IsSigned(payload, Signature(payload, now.AddMinutes(-6))));
        Assert.False(Webhook().IsSigned(payload, null));
        Assert.False(Webhook().IsSigned(payload, "t=abc,v1=zz"));
        Assert.False(Webhook(secret: null).IsSigned(payload, Signature(payload, now)));
        Assert.False(Webhook(secret: null).IsConfigured);
    }

    [Fact]
    public void Reads_the_attempt_of_a_completed_or_expired_session()
    {
        var id = Guid.NewGuid();
        string Event(string type, string? reference) =>
            """{"type":"TYPE","data":{"object":{"id":"cs_test_1","client_reference_id":REF}}}"""
                .Replace("TYPE", type, StringComparison.Ordinal).Replace("REF", reference is null ? "null" : $"\"{reference}\"", StringComparison.Ordinal);

        var completed = StripeWebhook.Read(Event("checkout.session.completed", id.ToString()))!;
        Assert.Equal((id, "cs_test_1"), (completed.PaymentId, completed.Callback["session_id"]));
        Assert.True(StripeWebhook.Read(Event("checkout.session.expired", id.ToString()))!.Callback.ContainsKey("canceled"));
        Assert.Null(StripeWebhook.Read(Event("payment_intent.created", id.ToString())));
        Assert.Null(StripeWebhook.Read(Event("checkout.session.completed", null)));
        Assert.Null(StripeWebhook.Read("not json"));
    }
}
