using System.Net;
using System.Net.Http.Json;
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

/// <summary>PayPal on PostgreSQL: a guest approves at PayPal and closes the browser; PayPal's checked webhook completes the order.</summary>
public sealed class PayPalApiTests(PayPalApiTests.PayPalFactory factory) : IClassFixture<PayPalApiTests.PayPalFactory>
{
    /// <summary>PayPal's API inside the test: a token on request, queued answers for everything else.</summary>
    public sealed class FakePayPal : HttpMessageHandler
    {
        public Queue<string> Replies { get; } = new();
        public List<(string Url, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/oauth2/token")
                return Json("""{"access_token":"A21AA-token","expires_in":32400}""");
            Calls.Add((request.RequestUri.ToString(), request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return Json(Replies.Dequeue());
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    public sealed class PayPalFactory : ApiFactory
    {
        public const string Email = "paypal-owner@shop.test";
        public const string Password = "paypal pass 2026"; // test-only value for this throwaway database

        public FakePayPal PayPal { get; } = new();

        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Database:AdminEmail"] = Email,
            ["Database:AdminPassword"] = Password,
            // Made-up values for the stubbed PayPal.
            ["Payments:PayPal:ClientId"] = "client",
            ["Payments:PayPal:ClientSecret"] = "test-only",
            ["Payments:PayPal:WebhookId"] = "WH-1",
            ["Payments:PayPal:Sandbox"] = "true",
            // The test shop prices in rials; real PayPal takes none, the stub does (written with two decimals).
            ["Payments:PayPal:Currencies"] = "IRR",
        };

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddHttpClient<PayPalGateway>().ConfigurePrimaryHttpMessageHandler(() => PayPal));
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<HttpResponseMessage> WebhookAsync(HttpClient client, string payload)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/paypal/webhook") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("PAYPAL-TRANSMISSION-ID", "69cd13f0");
        request.Headers.Add("PAYPAL-TRANSMISSION-TIME", "2026-11-29T09:00:00Z");
        request.Headers.Add("PAYPAL-CERT-URL", "https://api.sandbox.paypal.com/v1/notifications/certs/CERT");
        request.Headers.Add("PAYPAL-AUTH-ALGO", "SHA256withRSA");
        request.Headers.Add("PAYPAL-TRANSMISSION-SIG", "c2lnbmF0dXJl");
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task The_checked_webhook_captures_and_pays_once()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(PayPalFactory.Email, PayPalFactory.Password, false))).EnsureSuccessStatusCode();
        var word = Guid.NewGuid().ToString("N")[..6];
        var category = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync("/api/v1/admin/catalog/categories", new SaveCatalogNodeRequest([new("fa", $"پی‌پال {word}", null, null)])));
        var sub = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/categories/{category.Id}/subcategories", new SaveCatalogNodeRequest([new("fa", "زیر", null, null)])));
        var group = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/subcategories/{sub.Id}/groups", new SaveCatalogNodeRequest([new("fa", "گروه", null, null)])));
        var product = await ReadAsync<ProductEditView>(await admin.PostAsJsonAsync("/api/v1/admin/products", new SaveProductRequest(
            $"PPL-{word}", 100, null, 5, true, group.Id, [new("fa", $"بشقاب {word}", null, null)], [])));
        var post = await ReadAsync<ShippingMethodAdminView>(await admin.PostAsJsonAsync("/api/v1/admin/shipping",
            new SaveShippingMethodRequest([new("fa", "پست", null, null)], false, 10, 0, null, [], null, null, true, 0)));

        using var guest = factory.CreateClient();
        (await guest.PostAsJsonAsync("/api/v1/cart/items", new AddToCartRequest(product.Number, null, 1))).EnsureSuccessStatusCode();
        var placed = await ReadAsync<PlacedOrderView>(await guest.PostAsJsonAsync("/api/v1/checkout/orders?locale=fa", new PlaceOrderRequest(
            post.Id, null, new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false), false,
            $"paypal-{word}@example.com", null, null, null, null, 110)));
        var key = placed.Path[(placed.Path.IndexOf("key=", StringComparison.Ordinal) + 4)..];

        factory.PayPal.Replies.Enqueue("""{"id":"5O190127TN364715T","status":"PAYER_ACTION_REQUIRED","links":[{"href":"https://www.sandbox.paypal.com/checkoutnow?token=5O190127TN364715T","rel":"payer-action"}]}""");
        var redirect = await ReadAsync<PaymentRedirect>(await guest.PostAsJsonAsync($"/api/v1/orders/{placed.Number}/payments?key={key}", new StartPaymentRequest("paypal", "en")));
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=5O190127TN364715T", redirect.Url);
        var created = JsonElement.Parse(factory.PayPal.Calls[^1].Body!).GetProperty("purchase_units")[0];
        var paymentId = created.GetProperty("custom_id").GetString()!;
        Assert.Equal("110.00", created.GetProperty("amount").GetProperty("value").GetString());

        var approved = """{"id":"WH-1","event_type":"CHECKOUT.ORDER.APPROVED","resource":{"id":"5O190127TN364715T","status":"APPROVED","purchase_units":[{"custom_id":"PAYMENT"}]}}"""
            .Replace("PAYMENT", paymentId, StringComparison.Ordinal);
        var order = """{"id":"5O190127TN364715T","status":"STATUS","purchase_units":[{"custom_id":"PAYMENT","amount":{"currency_code":"IRR","value":"110.00"}CAPTURES}]}"""
            .Replace("PAYMENT", paymentId, StringComparison.Ordinal);
        using var paypal = factory.CreateClient();

        // PayPal says the event is not theirs: refused, nothing captured.
        factory.PayPal.Replies.Enqueue("""{"verification_status":"FAILURE"}""");
        Assert.Equal(HttpStatusCode.BadRequest, (await WebhookAsync(paypal, approved)).StatusCode);

        factory.PayPal.Replies.Enqueue("""{"verification_status":"SUCCESS"}""");
        factory.PayPal.Replies.Enqueue(order.Replace("STATUS", "APPROVED", StringComparison.Ordinal).Replace("CAPTURES", "", StringComparison.Ordinal));
        factory.PayPal.Replies.Enqueue(order.Replace("STATUS", "COMPLETED", StringComparison.Ordinal)
            .Replace("CAPTURES", ""","payments":{"captures":[{"id":"3C679366HH908993F","status":"COMPLETED"}]}""", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(paypal, approved)).StatusCode);
        Assert.EndsWith("/v2/checkout/orders/5O190127TN364715T/capture", factory.PayPal.Calls[^1].Url, StringComparison.Ordinal);

        // The event again: checked, but the attempt is done; nothing is captured twice.
        factory.PayPal.Replies.Enqueue("""{"verification_status":"SUCCESS"}""");
        var calls = factory.PayPal.Calls.Count;
        Assert.Equal(HttpStatusCode.OK, (await WebhookAsync(paypal, approved)).StatusCode);
        Assert.Equal(calls + 1, factory.PayPal.Calls.Count);

        var view = await ReadAsync<OrderView>(await guest.GetAsync($"/api/v1/orders/{placed.Number}?key={key}"));
        Assert.Equal(OrderStatus.Paid, view.Status);
        Assert.Equal(("PayPal", "3C679366HH908993F"), (Assert.Single(view.Payments).GatewayName, view.Payments[0].TransactionId));
    }
}
