using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OnlineShop.Api.Endpoints;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Common;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Payments;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Payments;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class PaymentServiceTests : DemoCatalogTestBase
{
    private SalesKit? _kit;

    private SalesKit Kit => _kit ??= new SalesKit(Database, Store);

    private const string Phone = "DEMO-PHN-001";

    private static readonly Dictionary<string, string> Back = new() { ["Status"] = "OK" };

    /// <summary>Places a guest order of one phone; returns it with its id.</summary>
    private async Task<(PlacedOrderView Order, Guid Id)> PlaceAsync(int quantity = 1)
    {
        var number = await NumberOfAsync(Phone);
        await using var db = Database.CreateContext();
        var owner = new CartOwner(null, CartService.NewGuestToken());
        await new CartService(db, Options.Create(Store)).AddAsync(owner, new AddToCartRequest(number, null, quantity), "en");
        var method = await db.ShippingMethods.Select(m => (Guid?)m.Id).FirstOrDefaultAsync()
            ?? (await new ShippingMethodService(db, Options.Create(Store)).CreateAsync(
                new SaveShippingMethodRequest([new LocalizedText("fa", "پست", null, null)], false, 5, 0, null, [], null, null, true, 0))).Value.Id;
        var checkout = Kit.Checkout(db);
        var total = (await checkout.QuoteAsync(owner, new CheckoutQuoteRequest("IR", method, null), "en")).Totals.Total;
        var address = new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false);
        var placed = (await checkout.PlaceAsync(owner, new PlaceOrderRequest(method, null, address, false, "sara@example.com", null, null, null, null, total), "en")).Value;
        return (placed, await db.Orders.Where(o => o.Number == placed.Number).Select(o => o.Id).SingleAsync());
    }

    private async Task<Payment> PaymentAsync()
    {
        await using var db = Database.CreateContext();
        return await db.Payments.AsNoTracking().OrderByDescending(p => p.StartedUtc).FirstAsync();
    }

    private async Task<Order> OrderAsync(Guid id)
    {
        await using var db = Database.CreateContext();
        return await db.Orders.AsNoTracking().SingleAsync(o => o.Id == id);
    }

    private static string KeyOf(PlacedOrderView order) =>
        Uri.UnescapeDataString(order.Path[(order.Path.IndexOf("key=", StringComparison.Ordinal) + 4)..]);

    [Fact]
    public async Task The_shop_is_told_about_a_new_order_and_its_online_payment_unless_alerts_are_off()
    {
        await SeedDemoAsync();
        var settings = (OnlineShop.Application.Settings.StoreSettingsState)Kit.Settings;
        settings.Update(OnlineShop.Application.Settings.StoreSettingsValues.Defaults with { ContactEmail = "owner@shop.test" });
        var (order, id) = await PlaceAsync();
        await using var db = Database.CreateContext();
        var payments = Kit.Payments(db);
        await payments.StartAsync(id, new StartPaymentRequest("fake", "en"));
        await payments.CompleteAsync((await PaymentAsync()).Id, Back);

        var toShop = Kit.Emails.Sent.Where(m => m.To == "owner@shop.test").ToList();
        Assert.Equal(2, toShop.Count);
        // In the shop's default language (fa), with the customer and a link into the back office; replies reach the customer.
        Assert.StartsWith($"سفارش تازهٔ {order.Number}", toShop[0].Subject, StringComparison.Ordinal);
        Assert.StartsWith($"سفارش {order.Number} پرداخت شد", toShop[1].Subject, StringComparison.Ordinal);
        Assert.Contains($"{Store.PublicUrl}/fa/admin/orders/{order.Number}", toShop[1].TextBody, StringComparison.Ordinal);
        Assert.Contains("sara@example.com", toShop[0].TextBody, StringComparison.Ordinal);
        Assert.Equal("sara@example.com", toShop[0].ReplyTo);

        settings.Update(OnlineShop.Application.Settings.StoreSettingsValues.Defaults with { ContactEmail = "owner@shop.test", OrderAlerts = false });
        await PlaceAsync();
        Assert.Equal(2, Kit.Emails.Sent.Count(m => m.To == "owner@shop.test"));
    }

    [Fact]
    public void A_shop_alert_falls_back_to_english_and_says_what_needs_attention()
    {
        var message = ShopAlertEmails.Create(ShopAlert.NeedsAttention, "xx", "owner@shop.test", "Shop", 1012, "12 EUR", "",
            "Payment TX-9 arrived, but the order could not be marked paid: refund it.", new Uri("https://shop.test/en/admin/orders/1012"), null);

        Assert.Equal("Order 1012 needs your attention · Shop", message.Subject);
        Assert.Contains("refund it.", message.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Customer:", message.TextBody, StringComparison.Ordinal);
        Assert.Null(message.ReplyTo);
        Assert.Contains("dir=\"ltr\"", message.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_confirmed_payment_pays_the_order_once()
    {
        await SeedDemoAsync();
        var (order, id) = await PlaceAsync();
        await using var db = Database.CreateContext();
        var payments = Kit.Payments(db);
        Assert.Equal([new PaymentGatewayView("fake", "Fake Pay")], payments.Gateways("EUR"));
        Assert.Empty(payments.Gateways("AMD"));
        Assert.True((await Kit.Queries(db).GetWithTokenAsync(order.Number, KeyOf(order)))!.Actions.CanPay);

        var redirect = await payments.StartAsync(id, new StartPaymentRequest("fake", "de"));
        Assert.Equal(PaymentRedirect.Get("https://pay.test/1").Url, redirect.Value.Url);
        var payment = await PaymentAsync();
        Assert.Equal((PaymentStatus.Started, "AUTH-1", order.Total, "EUR", "de"), (payment.Status, payment.Reference, payment.Amount, payment.Currency, payment.Locale));
        var started = Assert.Single(Kit.Gateway.Started);
        Assert.Equal((order.Number, $"{Store.PublicUrl}/api/v1/payments/{payment.Id}/return", "sara@example.com"), (started.OrderNumber, started.ReturnUrl, started.Email));
        // The items stay held while the customer is at the gateway.
        Assert.True((await OrderAsync(id)).PaymentDueUtc >= Database.Clock.GetUtcNow().UtcDateTime.AddMinutes(20));

        Database.Clock.Advance(TimeSpan.FromMinutes(2));
        var back = await payments.CompleteAsync(payment.Id, Back);
        Assert.Equal((order.Number, "de", PaymentStatus.Succeeded), (back!.OrderNumber, back.Locale, back.Status));
        // A guest comes back through a signed link of the order (signed anew, so not the same text).
        Assert.StartsWith($"order/{order.Number}?key=", back.Path, StringComparison.Ordinal);
        Assert.True(Kit.Links.IsValid(id, Uri.UnescapeDataString(back.Path[(back.Path.IndexOf("key=", StringComparison.Ordinal) + 4)..])));
        Assert.Equal("AUTH-1", Assert.Single(Kit.Gateway.Verified).Reference);
        Assert.Equal(OrderStatus.Paid, (await OrderAsync(id)).Status);
        Assert.Equal(1, await db.Invoices.CountAsync());

        // Coming back again (a reload, the gateway's second call) confirms nothing twice.
        Assert.Equal(PaymentStatus.Succeeded, (await payments.CompleteAsync(payment.Id, Back))!.Status);
        Assert.Single(Kit.Gateway.Verified);
        Assert.Null(await payments.CompleteAsync(Guid.NewGuid(), Back));

        var staff = (await Kit.Queries(db).GetForStaffAsync(order.Number))!;
        var shown = Assert.Single(staff.Payments);
        Assert.Equal(("Fake Pay", PaymentStatus.Succeeded, "TX-1", "6037-99**-****-1234"), (shown.GatewayName, shown.Status, shown.TransactionId, shown.CardMask));
        // The gateway's reference is for staff; nobody acted by hand.
        Assert.Contains(staff.History, h => h.Text == "Fake Pay TX-1" && h.IsInternal && !h.ByStaff);
        var guest = (await Kit.Queries(db).GetWithTokenAsync(order.Number, KeyOf(order)))!;
        Assert.False(guest.Actions.CanPay);
        Assert.Single(guest.Payments);
        Assert.Contains(Kit.Emails.Sent, m => m.Subject.StartsWith("Payment received", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Starting_is_refused_when_the_order_or_the_gateway_cannot_take_it()
    {
        await SeedDemoAsync();
        var (_, id) = await PlaceAsync();
        await using var db = Database.CreateContext();
        var payments = Kit.Payments(db);

        Assert.Equal(OrderErrors.NotFound, (await payments.StartAsync(Guid.NewGuid(), new StartPaymentRequest("fake", null))).Error!.Code);
        Assert.Equal(PaymentErrors.GatewayInvalid, (await payments.StartAsync(id, new StartPaymentRequest("other", null))).Error!.Code);
        Kit.Gateway.Currencies.Remove("EUR");
        Assert.Equal(PaymentErrors.GatewayInvalid, (await payments.StartAsync(id, new StartPaymentRequest("fake", null))).Error!.Code);
        Kit.Gateway.Currencies.Add("EUR");

        // The gateway does not answer: the attempt is recorded as failed and the customer may try again.
        Kit.Gateway.StartAnswer = GatewayStartResult.Failed("-9");
        Assert.Equal(PaymentErrors.GatewayFailed, (await payments.StartAsync(id, new StartPaymentRequest("fake", null))).Error!.Code);
        Assert.Equal((PaymentStatus.Failed, "-9"), ((await PaymentAsync()).Status, (await PaymentAsync()).Failure));
        Kit.Gateway.StartAnswer = null;

        for (var i = 1; i < Payment.MaxPerOrder; i++)
            Assert.True((await payments.StartAsync(id, new StartPaymentRequest("fake", null))).IsSuccess);
        Assert.Equal(PaymentErrors.TooMany, (await payments.StartAsync(id, new StartPaymentRequest("fake", null))).Error!.Code);

        // An order whose time ran out waits for no payment.
        var (_, late) = await PlaceAsync();
        Database.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(PaymentErrors.NotPayable, (await payments.StartAsync(late, new StartPaymentRequest("fake", null))).Error!.Code);
    }

    [Fact]
    public async Task A_refused_or_abandoned_payment_leaves_the_order_waiting()
    {
        await SeedDemoAsync();
        var (order, id) = await PlaceAsync();
        await using var db = Database.CreateContext();
        var payments = Kit.Payments(db);

        await payments.StartAsync(id, new StartPaymentRequest("fake", "en"));
        Kit.Gateway.VerifyAnswer = new GatewayVerifyResult(GatewayOutcome.Canceled);
        Assert.Equal(PaymentStatus.Canceled, (await payments.CompleteAsync((await PaymentAsync()).Id, Back))!.Status);

        Database.Clock.Advance(TimeSpan.FromSeconds(1));
        await payments.StartAsync(id, new StartPaymentRequest("fake", "en"));
        Kit.Gateway.VerifyAnswer = new GatewayVerifyResult(GatewayOutcome.Failed, Failure: "-51");
        Assert.Equal(PaymentStatus.Failed, (await payments.CompleteAsync((await PaymentAsync()).Id, Back))!.Status);
        Assert.Equal("-51", (await PaymentAsync()).Failure);

        // The gateway cannot be reached: nothing is decided, coming back again asks again.
        Database.Clock.Advance(TimeSpan.FromSeconds(1));
        await payments.StartAsync(id, new StartPaymentRequest("fake", "en"));
        var unsure = await PaymentAsync();
        Kit.Gateway.ThrowOnVerify = true;
        Assert.Equal(PaymentStatus.Started, (await payments.CompleteAsync(unsure.Id, Back))!.Status);
        Kit.Gateway.ThrowOnVerify = false;
        Kit.Gateway.VerifyAnswer = new GatewayVerifyResult(GatewayOutcome.Paid, "TX-9");
        Assert.Equal(PaymentStatus.Succeeded, (await payments.CompleteAsync(unsure.Id, Back))!.Status);
        Assert.Equal(OrderStatus.Paid, (await OrderAsync(id)).Status);

        var staff = (await Kit.Queries(db).GetForStaffAsync(order.Number))!;
        Assert.Equal([PaymentStatus.Canceled, PaymentStatus.Failed, PaymentStatus.Succeeded], staff.Payments.Select(p => p.Status));
        Assert.Equal("-51", staff.Payments[1].Failure);
        // Customers see only what went through, without the reasons.
        Assert.All((await Kit.Queries(db).GetWithTokenAsync(order.Number, KeyOf(order)))!.Payments, p => Assert.Equal((PaymentStatus.Succeeded, null), (p.Status, p.Failure)));
    }

    [Fact]
    public async Task A_payment_of_an_order_that_no_longer_waits_is_never_confirmed()
    {
        await SeedDemoAsync();
        var (order, id) = await PlaceAsync();
        await using var db = Database.CreateContext();
        var payments = Kit.Payments(db);
        await payments.StartAsync(id, new StartPaymentRequest("fake", null));
        Kit.StaffUserId = "staff-1";
        await Kit.Lifecycle(db).CancelAsync(order.Number, new OrderActionRequest("Out of stock"));

        var back = await payments.CompleteAsync((await PaymentAsync()).Id, Back);
        Assert.Equal(PaymentStatus.Failed, back!.Status);
        Assert.Equal("order_canceled", (await PaymentAsync()).Failure);
        // The gateway was not asked, so it gives the money back by itself.
        Assert.Empty(Kit.Gateway.Verified);
    }

    [Fact]
    public async Task Money_that_arrives_for_items_no_longer_there_is_flagged_for_a_refund()
    {
        await SeedDemoAsync();
        var (order, id) = await PlaceAsync();
        await using var db = Database.CreateContext();
        var payments = Kit.Payments(db);
        await payments.StartAsync(id, new StartPaymentRequest("fake", null));
        // The hold is gone and so is the stock (another order took it).
        var reference = OrderLifecycleService.ReservationReference(order.Number);
        await Kit.Reservations(db).ReleaseAsync(reference);
        var product = await db.Products.AsNoTracking().Where(p => p.SKU == Phone).Select(p => p.Id).SingleAsync();
        await TestLedger.For(db, Store).SetTotalAsync(new StockItem(product, null), 0, "test");

        Assert.Equal(PaymentStatus.Succeeded, (await payments.CompleteAsync((await PaymentAsync()).Id, Back))!.Status);
        Assert.Equal(OrderStatus.Pending, (await OrderAsync(id)).Status);
        var staff = (await Kit.Queries(db).GetForStaffAsync(order.Number))!;
        Assert.Contains(staff.History, h => h.IsInternal && h.Text!.Contains("refund it", StringComparison.Ordinal) && h.Text.Contains(OrderErrors.NotAvailable, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_order_waits_while_the_customer_pays_and_abandoned_attempts_expire()
    {
        await SeedDemoAsync();
        var (_, id) = await PlaceAsync();
        await using var db = Database.CreateContext();
        var payments = Kit.Payments(db);
        Database.Clock.Advance(TimeSpan.FromMinutes(10));
        await payments.StartAsync(id, new StartPaymentRequest("fake", null));

        // Past the checkout's 15 minutes, but inside the 20 at the gateway: neither the order nor the hold ends.
        Database.Clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(0, await Kit.Reservations(db).ReleaseExpiredAsync());
        Assert.Equal(0, await Kit.Lifecycle(db).CancelExpiredAsync());
        Assert.Equal(0, await payments.ExpireStaleAsync());

        Database.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(1, await Kit.Lifecycle(db).CancelExpiredAsync());
        Assert.Equal(1, await payments.ExpireStaleAsync());
        Assert.Equal(PaymentStatus.Expired, (await PaymentAsync()).Status);
    }
}

public sealed class GatewayRefundTests : DemoCatalogTestBase
{
    private SalesKit? _kit;

    private SalesKit Kit => _kit ??= new SalesKit(Database, Store);

    private static readonly Dictionary<string, string> Back = new() { ["Status"] = "OK" };

    /// <summary>A guest's order of one phone, paid online through the fake gateway; returns its number and the payment.</summary>
    private async Task<(long Number, Payment Payment)> PaidAsync(bool takeTheStock = false)
    {
        var number = await NumberOfAsync("DEMO-PHN-001");
        await using var db = Database.CreateContext();
        var owner = new CartOwner(null, CartService.NewGuestToken());
        await new CartService(db, Options.Create(Store)).AddAsync(owner, new AddToCartRequest(number, null, 1), "en");
        var method = (await new ShippingMethodService(db, Options.Create(Store)).CreateAsync(
            new SaveShippingMethodRequest([new LocalizedText("fa", "پست", null, null)], false, 5, 0, null, [], null, null, true, 0))).Value.Id;
        var checkout = Kit.Checkout(db);
        var total = (await checkout.QuoteAsync(owner, new CheckoutQuoteRequest("IR", method, null), "en")).Totals.Total;
        var placed = (await checkout.PlaceAsync(owner, new PlaceOrderRequest(method, null,
            new AddressInput(null, "Sara", "09121234567", "IR", null, "Tehran", "Valiasr 10", null, null, false), false, "sara@example.com", null, null, null, null, total), "en")).Value;
        var orderId = await db.Orders.Where(o => o.Number == placed.Number).Select(o => o.Id).SingleAsync();
        await Kit.Payments(db).StartAsync(orderId, new StartPaymentRequest("fake", "en"));
        if (takeTheStock)
        {
            // The money arrives for items no longer there: the order cannot take it.
            await Kit.Reservations(db).ReleaseAsync(OrderLifecycleService.ReservationReference(placed.Number));
            var product = await db.Products.AsNoTracking().Where(p => p.SKU == "DEMO-PHN-001").Select(p => p.Id).SingleAsync();
            await TestLedger.For(db, Store).SetTotalAsync(new StockItem(product, null), 0, "test");
        }
        var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.OrderId == orderId);
        await Kit.Payments(db).CompleteAsync(payment.Id, Back);
        return (placed.Number, await db.Payments.AsNoTracking().SingleAsync(p => p.Id == payment.Id));
    }

    [Fact]
    public async Task Staff_pay_back_through_the_gateway_never_more_than_the_payment()
    {
        await SeedDemoAsync();
        var (number, payment) = await PaidAsync();
        Kit.StaffUserId = "staff-1";
        await using var db = Database.CreateContext();
        var returns = Kit.Returns(db);
        Assert.Equal(payment.Amount, Assert.Single((await Kit.Queries(db).GetForStaffAsync(number))!.Payments).RefundableOnline);

        Assert.True((await returns.RefundAsync(number, new RecordRefundRequest(10, null, "Scratched box", null, payment.Id))).IsSuccess);
        var sent = Assert.Single(Kit.Gateway.Refunded);
        Assert.Equal((payment.Id, "TX-1", 10m, "EUR", ReturnService.RefundKey(payment.Id, 0)), (sent.PaymentId, sent.TransactionId, sent.Amount, sent.Currency, sent.IdempotencyKey));
        var refund = await db.Refunds.AsNoTracking().SingleAsync();
        Assert.Equal(("Fake Pay", payment.Id, "RF-1", "Scratched box"), (refund.Method, refund.PaymentId, refund.GatewayReference, refund.Note));

        var staff = (await Kit.Queries(db).GetForStaffAsync(number))!;
        Assert.Equal(payment.Amount - 10, staff.Payments[0].RefundableOnline);
        // The next refund of the same payment is a new one at the gateway.
        Assert.True((await returns.RefundAsync(number, new RecordRefundRequest(payment.Amount - 10, null, null, null, payment.Id))).IsSuccess);
        Assert.Equal(ReturnService.RefundKey(payment.Id, 1), Kit.Gateway.Refunded[1].IdempotencyKey);
        Assert.Equal(OrderErrors.RefundTooMuch, Code(await returns.RefundAsync(number, new RecordRefundRequest(1, null, null, null, payment.Id))));
        Assert.Equal(2, Kit.Gateway.Refunded.Count);
        Assert.Equal(0, (await Kit.Queries(db).GetForStaffAsync(number))!.Payments[0].RefundableOnline);
        // The customer is told about each.
        Assert.Equal(2, Kit.Emails.Sent.Count(m => m.Subject.StartsWith("Refund", StringComparison.Ordinal)));
    }

    private static string? Code<T>(Result<T> result) => result.Error?.Code;

    [Fact]
    public async Task Nothing_is_recorded_when_the_gateway_does_not_pay_back()
    {
        await SeedDemoAsync();
        var (number, payment) = await PaidAsync();
        Kit.StaffUserId = "staff-1";
        await using var db = Database.CreateContext();
        var returns = Kit.Returns(db);

        Assert.Equal(OrderErrors.RefundPaymentInvalid, Code(await returns.RefundAsync(number, new RecordRefundRequest(5, null, null, null, Guid.NewGuid()))));
        Kit.Gateway.RefundAnswer = new GatewayRefundResult(RefundOutcome.Failed, Failure: "charge_disputed");
        Assert.Equal(OrderErrors.RefundGatewayFailed, Code(await returns.RefundAsync(number, new RecordRefundRequest(5, null, null, null, payment.Id))));
        Kit.Gateway.RefundAnswer = new GatewayRefundResult(RefundOutcome.Unknown, Failure: "http_503");
        Assert.Equal(OrderErrors.RefundGatewayFailed, Code(await returns.RefundAsync(number, new RecordRefundRequest(5, null, null, null, payment.Id))));
        // Asked twice with the same key: a retry after an unknown answer repeats the same refund.
        Assert.Equal(Kit.Gateway.Refunded[0].IdempotencyKey, Kit.Gateway.Refunded[1].IdempotencyKey);
        Assert.False(await db.Refunds.AnyAsync());

        // A gateway without a refund API: by hand only.
        Kit.Gateway.CanRefund = false;
        Assert.Equal(0, (await Kit.Queries(db).GetForStaffAsync(number))!.Payments[0].RefundableOnline);
        Assert.Equal(OrderErrors.RefundGatewayFailed, Code(await returns.RefundAsync(number, new RecordRefundRequest(5, null, null, null, payment.Id))));
        Assert.True((await returns.RefundAsync(number, new RecordRefundRequest(5, "Bank transfer", null, null))).IsSuccess);
        Assert.Equal(("Bank transfer", (Guid?)null), (await db.Refunds.Select(r => new ValueTuple<string, Guid?>(r.Method, r.PaymentId)).SingleAsync()));
    }

    [Fact]
    public async Task Money_for_an_order_that_could_not_take_it_goes_back_through_its_gateway()
    {
        await SeedDemoAsync();
        var (number, payment) = await PaidAsync(takeTheStock: true);
        Assert.Equal(PaymentStatus.Succeeded, payment.Status);
        Kit.StaffUserId = "staff-1";
        await using var db = Database.CreateContext();
        var staff = (await Kit.Queries(db).GetForStaffAsync(number))!;
        Assert.Equal((OrderStatus.Pending, 0m, true), (staff.Status, staff.Refundable, staff.Actions.CanRefund));

        var returns = Kit.Returns(db);
        // Not paid by hand (no invoice), but the money that did arrive can go back.
        Assert.Equal(OrderErrors.NoInvoice, Code(await returns.RefundAsync(number, new RecordRefundRequest(payment.Amount, "Cash", null, null))));
        Assert.True((await returns.RefundAsync(number, new RecordRefundRequest(payment.Amount, null, null, null, payment.Id))).IsSuccess);
        Assert.False((await Kit.Queries(db).GetForStaffAsync(number))!.Actions.CanRefund);
    }

    [Fact]
    public void A_refund_by_hand_says_how_one_through_a_gateway_need_not()
    {
        var validator = new RecordRefundRequestValidator();
        Assert.False(validator.Validate(new RecordRefundRequest(5, null, null, null)).IsValid);
        Assert.False(validator.Validate(new RecordRefundRequest(5, " ", null, null)).IsValid);
        Assert.True(validator.Validate(new RecordRefundRequest(5, null, null, null, Guid.NewGuid())).IsValid);
        Assert.True(validator.Validate(new RecordRefundRequest(5, "Card", null, null)).IsValid);
    }
}

public sealed class PaymentEndpointTests
{
    [Theory]
    [InlineData("/api/v1/payments/0190a1b2-0000-7000-8000-000000000001/return", true)]
    [InlineData("/API/V1/payments/x/RETURN", true)]
    [InlineData("/api/v1/payments/gateways", false)]
    [InlineData("/api/v1/orders/1001/payments", false)]
    [InlineData("/api/v1/account/return", false)]
    public void Only_the_gateway_return_skips_the_cross_site_check(string path, bool expected) =>
        Assert.Equal(expected, PaymentEndpoints.IsGatewayReturn(new Microsoft.AspNetCore.Http.PathString(path)));

    [Theory]
    [InlineData(PaymentStatus.Succeeded, "account/orders/1001", "/fa/account/orders/1001?payment=paid")]
    [InlineData(PaymentStatus.Canceled, "order/1001?key=abc", "/fa/order/1001?key=abc&payment=canceled")]
    [InlineData(PaymentStatus.Started, "account/orders/1001", "/fa/account/orders/1001?payment=pending")]
    [InlineData(PaymentStatus.Failed, "account/orders/1001", "/fa/account/orders/1001?payment=failed")]
    [InlineData(PaymentStatus.Expired, "account/orders/1001", "/fa/account/orders/1001?payment=failed")]
    public void The_customer_comes_back_to_the_order_page_with_the_outcome(PaymentStatus status, string path, string expected) =>
        Assert.Equal(expected, PaymentEndpoints.ReturnPath(new PaymentReturn(1001, "fa", path, status)));

    [Fact]
    public void The_test_bank_page_posts_the_outcome_back()
    {
        var id = Guid.Parse("0190a1b2-0000-7000-8000-000000000001");
        var page = PaymentEndpoints.TestPage(id, new TestPaymentView(1001, 12.5m, "EUR"));

        Assert.Contains($"action=\"/api/v1/payments/{id}/return\"", page, StringComparison.Ordinal);
        Assert.Contains("name=\"outcome\" value=\"paid\"", page, StringComparison.Ordinal);
        Assert.Contains("Order 1001: 12.5 EUR", page, StringComparison.Ordinal);
    }
}

public sealed class TestPaymentGatewayTests
{
    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "OnlineShop";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static TestPaymentGateway Gateway(bool enabled, string environment, string publicUrl) =>
        new(Options.Create(new PaymentOptions { Test = new TestGatewayOptions { Enabled = enabled } }),
            Options.Create(new StoreOptions { PublicUrl = publicUrl, Locales = "en" }), new Environment(environment));

    [Theory]
    [InlineData(true, "Development", "http://localhost:3000", true)]
    [InlineData(true, "Development", "http://shop.test", true)]
    [InlineData(false, "Development", "http://localhost:3000", false)]
    [InlineData(true, "Production", "http://localhost:3000", false)]
    [InlineData(true, "Development", "https://shop.example.com", false)]
    public void Works_only_when_switched_on_on_a_developer_machine(bool enabled, string environment, string publicUrl, bool expected) =>
        Assert.Equal(expected, Gateway(enabled, environment, publicUrl).IsEnabled);

    [Fact]
    public async Task Pays_back_at_once()
    {
        var gateway = Gateway(true, "Development", "http://localhost:3000");
        Assert.True(gateway.CanRefund);
        var refund = await gateway.RefundAsync(new GatewayRefundRequest(Guid.NewGuid(), "k", "TEST-1", "TEST", 5, "EUR"));
        Assert.Equal(RefundOutcome.Refunded, refund.Outcome);
        Assert.StartsWith("TEST-R-", refund.Reference, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sends_to_its_page_and_reads_the_outcome()
    {
        var gateway = Gateway(true, "Development", "http://localhost:3000/");
        var id = Guid.NewGuid();
        var started = await gateway.StartAsync(new GatewayStartRequest(id, 1001, 10, "EUR", "http://localhost:3000/api/v1/payments/x/return", "en", null, null, "Order 1001"));
        Assert.Equal($"http://localhost:3000/api/v1/payments/{id}/test", started.Redirect!.Url);

        static GatewayVerifyRequest Back(string? outcome) =>
            new(Guid.NewGuid(), "TEST", 10, "EUR", outcome is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["outcome"] = outcome });
        var paid = await gateway.VerifyAsync(Back("paid"));
        Assert.Equal(GatewayOutcome.Paid, paid.Outcome);
        Assert.StartsWith("TEST-", paid.TransactionId, StringComparison.Ordinal);
        Assert.Equal(GatewayOutcome.Canceled, (await gateway.VerifyAsync(Back("canceled"))).Outcome);
        Assert.Equal(GatewayOutcome.Failed, (await gateway.VerifyAsync(Back("declined"))).Outcome);
        Assert.Equal(GatewayOutcome.Failed, (await gateway.VerifyAsync(Back(null))).Outcome);
    }
}
