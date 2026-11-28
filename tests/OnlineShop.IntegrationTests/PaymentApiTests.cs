using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Payments;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Sales;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>Online payment on PostgreSQL: a guest pays through a gateway that posts back from its own site, once.</summary>
public sealed class PaymentApiTests(PaymentApiTests.PaymentFactory factory) : IClassFixture<PaymentApiTests.PaymentFactory>
{
    /// <summary>A gateway inside the test: it "takes" the money when the bank's form says State=OK.</summary>
    public sealed class BankGateway : IPaymentGateway
    {
        public string Key => "bank";
        public string Name => "Test Bank";
        public bool IsEnabled => true;
        public List<GatewayStartRequest> Started { get; } = [];
        public int Verified { get; private set; }
        public List<GatewayRefundRequest> Refunds { get; } = [];

        public bool CanRefund => true;

        public Task<GatewayRefundResult> RefundAsync(GatewayRefundRequest request, CancellationToken cancellationToken = default)
        {
            Refunds.Add(request);
            return Task.FromResult(new GatewayRefundResult(RefundOutcome.Refunded, $"BANK-R-{Refunds.Count}"));
        }

        public bool Supports(string currency) => true;

        public Task<GatewayStartResult> StartAsync(GatewayStartRequest request, CancellationToken cancellationToken = default)
        {
            Started.Add(request);
            return Task.FromResult(GatewayStartResult.Started($"REF-{Started.Count}", new PaymentRedirect(
                "https://bank.test/pay", PaymentRedirectMethod.Post, new Dictionary<string, string> { ["RefId"] = $"REF-{Started.Count}" })));
        }

        public Task<GatewayVerifyResult> VerifyAsync(GatewayVerifyRequest request, CancellationToken cancellationToken = default)
        {
            Verified++;
            return Task.FromResult(request.Callback.GetValueOrDefault("State") == "OK" && request.Callback.GetValueOrDefault("RefId") == request.Reference
                ? new GatewayVerifyResult(GatewayOutcome.Paid, "RRN-77", "6037-99**-****-1234")
                : new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "declined"));
        }
    }

    public sealed class PaymentFactory : ApiFactory
    {
        public const string Email = "pay-owner@shop.test";
        public const string Password = "pay pass 2026"; // test-only value for this throwaway database

        public BankGateway Bank { get; } = new();

        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Database:AdminEmail"] = Email,
            ["Database:AdminPassword"] = Password,
        };

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<IPaymentGateway>(Bank));
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    [Fact]
    public async Task A_guest_pays_at_the_bank_and_the_order_is_paid_once()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(PaymentFactory.Email, PaymentFactory.Password, false))).EnsureSuccessStatusCode();
        var word = Guid.NewGuid().ToString("N")[..6];
        var category = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync("/api/v1/admin/catalog/categories", new SaveCatalogNodeRequest([new("fa", $"پرداخت {word}", null, null)])));
        var sub = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/categories/{category.Id}/subcategories", new SaveCatalogNodeRequest([new("fa", "زیر", null, null)])));
        var group = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/subcategories/{sub.Id}/groups", new SaveCatalogNodeRequest([new("fa", "گروه", null, null)])));
        var product = await ReadAsync<ProductEditView>(await admin.PostAsJsonAsync("/api/v1/admin/products", new SaveProductRequest(
            $"PAY-{word}", 100, null, 5, true, group.Id, [new("fa", $"قوری {word}", null, null)], [])));
        var post = await ReadAsync<ShippingMethodAdminView>(await admin.PostAsJsonAsync("/api/v1/admin/shipping",
            new SaveShippingMethodRequest([new("fa", "پست", null, null)], false, 10, 0, null, [], null, null, true, 0)));

        using var guest = factory.CreateClient();
        (await guest.PostAsJsonAsync("/api/v1/cart/items", new AddToCartRequest(product.Number, null, 1))).EnsureSuccessStatusCode();
        var placed = await ReadAsync<PlacedOrderView>(await guest.PostAsJsonAsync("/api/v1/checkout/orders?locale=fa", new PlaceOrderRequest(
            post.Id, null, new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false), false,
            $"guest-{word}@example.com", null, null, null, null, 110)));
        var key = placed.Path[(placed.Path.IndexOf("key=", StringComparison.Ordinal) + 4)..];

        // The shop offers its gateways (the development one never outside a developer's machine).
        var gateways = await ReadAsync<List<PaymentGatewayView>>(await guest.GetAsync("/api/v1/payments/gateways"));
        Assert.Equal(["bank"], gateways.Select(g => g.Key));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.PostAsJsonAsync($"/api/v1/orders/{placed.Number}/payments?key=wrong", new StartPaymentRequest("bank", "en"))).StatusCode);

        var redirect = await ReadAsync<PaymentRedirect>(await guest.PostAsJsonAsync($"/api/v1/orders/{placed.Number}/payments?key={key}", new StartPaymentRequest("bank", "en")));
        Assert.Equal(("https://bank.test/pay", PaymentRedirectMethod.Post, "REF-1"), (redirect.Url, redirect.Method, redirect.Fields["RefId"]));
        var started = Assert.Single(factory.Bank.Started);
        Assert.Equal(110m, started.Amount);
        var back = new Uri(started.ReturnUrl).AbsolutePath;

        // The bank posts the customer back from its own site: no cookie, a foreign Origin.
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        async Task<HttpResponseMessage> PostBackAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, back)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["RefId"] = "REF-1", ["State"] = "OK" }),
            };
            request.Headers.Add("Origin", "https://bank.test");
            return await browser.SendAsync(request);
        }
        using var first = await PostBackAsync();
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.StartsWith($"/en/order/{placed.Number}?key=", first.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.EndsWith("&payment=paid", first.Headers.Location.OriginalString, StringComparison.Ordinal);
        using var again = await PostBackAsync();
        Assert.EndsWith("&payment=paid", again.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Equal(1, factory.Bank.Verified);

        var order = await ReadAsync<OrderView>(await guest.GetAsync($"/api/v1/orders/{placed.Number}?key={key}"));
        Assert.Equal(OrderStatus.Paid, order.Status);
        var payment = Assert.Single(order.Payments);
        Assert.Equal(("Test Bank", PaymentStatus.Succeeded, "RRN-77"), (payment.GatewayName, payment.Status, payment.TransactionId));
        Assert.NotNull(order.Invoice);
        Assert.False(order.Actions.CanPay);

        // Staff pay part of it back through the bank, then the rest is refused (more than the payment).
        var staffView = await ReadAsync<OrderView>(await admin.GetAsync($"/api/v1/admin/orders/{placed.Number}"));
        var paid = Assert.Single(staffView.Payments);
        Assert.Equal(110m, paid.RefundableOnline);
        Assert.Equal(30m, await ReadAsync<decimal>(await admin.PostAsJsonAsync($"/api/v1/admin/orders/{placed.Number}/refunds", new RecordRefundRequest(30, null, "damaged", null, paid.Id))));
        var refund = Assert.Single(factory.Bank.Refunds);
        Assert.Equal(("RRN-77", 30m, "IRR"), (refund.TransactionId, refund.Amount, refund.Currency));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/v1/admin/orders/{placed.Number}/refunds", new RecordRefundRequest(81, null, null, null, paid.Id))).StatusCode);
        staffView = await ReadAsync<OrderView>(await admin.GetAsync($"/api/v1/admin/orders/{placed.Number}"));
        Assert.Equal((80m, "Test Bank"), (staffView.Payments[0].RefundableOnline, Assert.Single(staffView.Refunds).Method));
        Assert.Equal(HttpStatusCode.Conflict, (await guest.PostAsJsonAsync($"/api/v1/orders/{placed.Number}/payments?key={key}", new StartPaymentRequest("bank", "en"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/api/v1/payments/{Guid.NewGuid()}/return")).StatusCode);
    }

    [Fact]
    public async Task An_order_in_toman_is_converted_and_paid_in_toman()
    {
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(PaymentFactory.Email, PaymentFactory.Password, false))).EnsureSuccessStatusCode();
        // The shop's prices are in rial; customers may also order in toman (a tenth, whole tomans).
        (await admin.PostAsJsonAsync("/api/v1/admin/currencies", new OnlineShop.Application.Pricing.SaveCurrencyRequest("IRT", "تومان", 0, 1, 0.1m, false, true, 1)))
            .EnsureSuccessStatusCode();
        var word = Guid.NewGuid().ToString("N")[..6];
        var category = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync("/api/v1/admin/catalog/categories", new SaveCatalogNodeRequest([new("fa", $"تومان {word}", null, null)])));
        var sub = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/categories/{category.Id}/subcategories", new SaveCatalogNodeRequest([new("fa", "زیر", null, null)])));
        var group = await ReadAsync<CatalogNodeView>(await admin.PostAsJsonAsync($"/api/v1/admin/catalog/subcategories/{sub.Id}/groups", new SaveCatalogNodeRequest([new("fa", "گروه", null, null)])));
        var product = await ReadAsync<ProductEditView>(await admin.PostAsJsonAsync("/api/v1/admin/products", new SaveProductRequest(
            $"IRT-{word}", 125, null, 5, true, group.Id, [new("fa", $"فنجان {word}", null, null)], [])));
        var post = await ReadAsync<ShippingMethodAdminView>(await admin.PostAsJsonAsync("/api/v1/admin/shipping",
            new SaveShippingMethodRequest([new("fa", $"پیک {word}", null, null)], false, 30, 0, null, [], null, null, true, 0)));

        using var guest = factory.CreateClient();
        (await guest.PostAsJsonAsync("/api/v1/cart/items", new AddToCartRequest(product.Number, null, 2))).EnsureSuccessStatusCode();
        var view = await ReadAsync<CheckoutView>(await guest.GetAsync("/api/v1/checkout?locale=fa"));
        Assert.Equal(["IRR", "IRT"], view.Currencies.Select(c => c.Code));

        // 125 rial → 12.5 → 13 toman (whole tomans, half away from zero) × 2; shipping 30 → 3.
        var quote = await ReadAsync<CheckoutQuote>(await guest.PostAsJsonAsync("/api/v1/checkout/quote?locale=fa", new CheckoutQuoteRequest("IR", post.Id, null, "IRT")));
        Assert.Equal(("IRT", 26m, 3m, 29m), (quote.Currency, quote.Totals.Subtotal, quote.Totals.Shipping, quote.Totals.Total));

        var placed = await ReadAsync<PlacedOrderView>(await guest.PostAsJsonAsync("/api/v1/checkout/orders?locale=fa", new PlaceOrderRequest(
            post.Id, null, new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false), false,
            $"toman-{word}@example.com", null, null, null, null, 29, "IRT")));
        Assert.Equal((29m, "IRT"), (placed.Total, placed.Currency));
        var key = placed.Path[(placed.Path.IndexOf("key=", StringComparison.Ordinal) + 4)..];
        var order = await ReadAsync<OrderView>(await guest.GetAsync($"/api/v1/orders/{placed.Number}?key={key}"));
        Assert.Equal(("IRT", 13m), (order.Currency, Assert.Single(order.Lines).UnitPrice));

        await ReadAsync<PaymentRedirect>(await guest.PostAsJsonAsync($"/api/v1/orders/{placed.Number}/payments?key={key}", new StartPaymentRequest("bank", "fa")));
        Assert.Equal((29m, "IRT"), (factory.Bank.Started[^1].Amount, factory.Bank.Started[^1].Currency));
    }
}
