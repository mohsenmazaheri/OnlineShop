using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Payments;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Payments;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>Stripe on PostgreSQL: a guest closes the browser after paying, and Stripe's signed webhook completes the order.</summary>
public sealed class StripeApiTests(StripeApiTests.StripeFactory factory) : IClassFixture<StripeApiTests.StripeFactory>
{
    // Made-up values for the stubbed Stripe; never a real account's.
    private const string WebhookSecret = "whsec_test_stub";

    /// <summary>Stripe's API inside the test: queued answers, recorded requests.</summary>
    public sealed class FakeStripe : HttpMessageHandler
    {
        public Queue<string> Replies { get; } = new();
        public List<(string Url, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.RequestUri!.ToString(), request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Replies.Dequeue(), Encoding.UTF8, "application/json") };
        }
    }

    public sealed class StripeFactory : ApiFactory
    {
        public const string Email = "stripe-owner@shop.test";
        public const string Password = "stripe pass 2026"; // test-only value for this throwaway database

        public FakeStripe Stripe { get; } = new();

        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Database:AdminEmail"] = Email,
            ["Database:AdminPassword"] = Password,
            ["Payments:Stripe:SecretKey"] = "sk_test_stub",
            ["Payments:Stripe:WebhookSecret"] = WebhookSecret,
            // The test shop prices in rials; real Stripe takes none, the stub does.
            ["Payments:Stripe:Currencies"] = "IRR",
        };

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddHttpClient<StripeGateway>().ConfigurePrimaryHttpMessageHandler(() => Stripe));
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static string Signed(string payload)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(WebhookSecret), Encoding.UTF8.GetBytes($"{t}.{payload}"));
        return $"t={t},v1={Convert.ToHexStringLower(mac)}";
    }

    private static async Task<HttpResponseMessage> WebhookAsync(HttpClient client, string payload, string signature)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/stripe/webhook") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", signature);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task The_signed_webhook_captures_and_pays_once()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(StripeFactory.Email, StripeFactory.Password, false))).EnsureSuccessStatusCode();
        var word = Guid.NewGuid().ToString("N")[..6];
        var category = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync("/api/v1/admin/catalog/categories", new SaveCatalogNodeRequest([new("fa", $"استرایپ {word}", null, null)])));
        var sub = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/categories/{category.Id}/subcategories", new SaveCatalogNodeRequest([new("fa", "زیر", null, null)])));
        var group = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/subcategories/{sub.Id}/groups", new SaveCatalogNodeRequest([new("fa", "گروه", null, null)])));
        var product = await ReadAsync<ProductEditView>(await admin.PostAsJsonAsync("/api/v1/admin/products", new SaveProductRequest(
            $"STR-{word}", 100, null, 5, true, group.Id, [new("fa", $"لیوان {word}", null, null)], [])));
        var post = await ReadAsync<ShippingMethodAdminView>(await admin.PostAsJsonAsync("/api/v1/admin/shipping",
            new SaveShippingMethodRequest([new("fa", "پست", null, null)], false, 10, 0, null, [], null, null, true, 0)));

        using var guest = factory.CreateClient();
        (await guest.PostAsJsonAsync("/api/v1/cart/items", new AddToCartRequest(product.Number, null, 1))).EnsureSuccessStatusCode();
        var placed = await ReadAsync<PlacedOrderView>(await guest.PostAsJsonAsync("/api/v1/checkout/orders?locale=fa", new PlaceOrderRequest(
            post.Id, null, new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false), false,
            $"stripe-{word}@example.com", null, null, null, null, 110)));
        var key = placed.Path[(placed.Path.IndexOf("key=", StringComparison.Ordinal) + 4)..];

        factory.Stripe.Replies.Enqueue("""{"id":"cs_test_1","url":"https://checkout.stripe.com/c/pay/cs_test_1"}""");
        var redirect = await ReadAsync<PaymentRedirect>(await guest.PostAsJsonAsync($"/api/v1/orders/{placed.Number}/payments?key={key}", new StartPaymentRequest("stripe", "en")));
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_1", redirect.Url);
        var form = factory.Stripe.Calls[^1].Body!.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));
        var paymentId = form["client_reference_id"];
        Assert.Equal("11000", form["line_items[0][price_data][unit_amount]"]);

        // The customer paid and closed the browser; Stripe tells the shop.
        var completed = """{"id":"evt_1","type":"checkout.session.completed","data":{"object":{"id":"cs_test_1","client_reference_id":"PAYMENT"}}}""".Replace("PAYMENT", paymentId, StringComparison.Ordinal);
        using var stripe = factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await WebhookAsync(stripe, completed, "t=1,v1=00")).StatusCode);
        factory.Stripe.Replies.Enqueue("""
            {"id":"cs_test_1","client_reference_id":"PAYMENT","status":"complete",
             "payment_intent":{"id":"pi_1","status":"requires_capture","amount":11000,"currency":"irr","latest_charge":{"payment_method_details":{"card":{"brand":"visa","last4":"4242"}}}}}
            """.Replace("PAYMENT", paymentId, StringComparison.Ordinal));
        factory.Stripe.Replies.Enqueue("""{"id":"pi_1","status":"succeeded"}""");
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(stripe, completed, Signed(completed))).StatusCode);
        Assert.EndsWith("/v1/payment_intents/pi_1/capture", factory.Stripe.Calls[^1].Url, StringComparison.Ordinal);

        // Stripe sends events again; nothing is captured twice. Other events are acknowledged.
        var calls = factory.Stripe.Calls.Count;
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(stripe, completed, Signed(completed))).StatusCode);
        const string other = """{"id":"evt_2","type":"charge.updated","data":{"object":{"id":"ch_1"}}}""";
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(stripe, other, Signed(other))).StatusCode);
        Assert.Equal(calls, factory.Stripe.Calls.Count);

        var order = await ReadAsync<OrderView>(await guest.GetAsync($"/api/v1/orders/{placed.Number}?key={key}"));
        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(("pi_1", "visa •••• 4242"), (Assert.Single(order.Payments).TransactionId, order.Payments[0].CardMask));
    }
}
