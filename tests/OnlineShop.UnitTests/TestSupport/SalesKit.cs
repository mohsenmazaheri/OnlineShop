using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Customers;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Sales;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Sales;

namespace OnlineShop.UnitTests.TestSupport;

/// <summary>Checkout and order services over one test database, with captured emails and SMS.</summary>
internal sealed class SalesKit(SqliteTestDatabase database, StoreOptions store, FakeAccountIdentity? identity = null)
{
    public FakeAccountIdentity Identity { get; } = identity ?? new FakeAccountIdentity();
    public CapturingEmailSender Emails { get; } = new();
    public CapturingSmsSender Sms { get; } = new();
    public bool SmsEnabled { get; set; }
    public IOrderLinks Links { get; } = new DataProtectionOrderLinks(new EphemeralDataProtectionProvider());
    public FakeWebPushSender Push { get; } = new();
    public FakePaymentGateway Gateway { get; } = new();

    /// <summary>What the admin changed (nothing until a test updates it).</summary>
    public OnlineShop.Application.Settings.IStoreSettings Settings => _settings ??= TestStoreSettings.For(store);

    private OnlineShop.Application.Settings.IStoreSettings? _settings;

    /// <summary>The staff member acting (null: the shop itself).</summary>
    public string? StaffUserId { get; set; }

    public OrderNotifier Notifier(AppDbContext db, StoreOptions? options = null) =>
        new(db, Emails, Sms, new FixedSmsCapability(SmsEnabled), Links,
            new PushSubscriptionService(db, Push, Options.Create(options ?? store), NullLogger<PushSubscriptionService>.Instance),
            Options.Create(options ?? store), TestStoreSettings.For(options ?? store), NullLogger<OrderNotifier>.Instance);

    /// <summary>Emails to the shop (to the same capture; on once a test gives <see cref="Settings"/> a contact address).</summary>
    public ShopAlerts Alerts(AppDbContext db, StoreOptions? options = null) =>
        new(db, Emails, Options.Create(options ?? store), Settings, NullLogger<ShopAlerts>.Instance);

    public StockReservationService Reservations(AppDbContext db, StoreOptions? options = null) =>
        new(db, TestLedger.For(db, options ?? store), TestSearch.Refresh(db), database.Clock, Options.Create(new InventoryOptions()), Options.Create(options ?? store));

    public CheckoutService Checkout(AppDbContext db, StoreOptions? options = null)
    {
        var o = Options.Create(options ?? store);
        var phones = new PhoneNumberNormalizer();
        return new CheckoutService(
            db, new CartService(db, o), new AddressService(db, phones, o), new ShippingMethodService(db, o),
            new DiscountCodeService(db, database.Clock), new TaxSettingsService(db), Reservations(db, options),
            new FakeAccountDataIdentity(Identity), phones, new FixedSmsCapability(SmsEnabled), Notifier(db, options), Alerts(db, options),
            new OnlineShop.Application.Pricing.CurrencyService(db, o, new OnlineShop.Application.Pricing.NoExchangeRateSource(), database.Clock), [Gateway],
            database.Clock, o, options is null ? Settings : TestStoreSettings.For(options, values: Settings.Values));
    }

    public OrderLifecycleService Lifecycle(AppDbContext db) =>
        new(db, Reservations(db), new DiscountCodeService(db, database.Clock), TestLedger.For(db, store), new SalesSettingsService(db), Notifier(db), Alerts(db),
            new FixedCurrentUser(StaffUserId), TestStoreSettings.For(store), database.Clock);

    public ReturnService Returns(AppDbContext db) =>
        new(db, TestLedger.For(db, store), new SalesSettingsService(db), Notifier(db), Alerts(db), new FixedCurrentUser(StaffUserId), [Gateway], CreditNotes(db), database.Clock);

    public CreditNoteService CreditNotes(AppDbContext db) =>
        new(db, new SalesSettingsService(db), Settings, database.Clock, NullLogger<CreditNoteService>.Instance);

    public OrderQueries Queries(AppDbContext db) => new(db, Links, new SalesSettingsService(db), [Gateway], Settings, database.Clock);

    public OnlineShop.Application.Payments.PaymentService Payments(AppDbContext db) =>
        new(db, [Gateway], Reservations(db), Lifecycle(db), Notifier(db), Options.Create(new OnlineShop.Application.Payments.PaymentOptions()),
            Options.Create(store), Settings, database.Clock, NullLogger<OnlineShop.Application.Payments.PaymentService>.Instance);
}

/// <summary>A gateway that answers as told and remembers what it was asked.</summary>
internal sealed class FakePaymentGateway : OnlineShop.Application.Payments.IPaymentGateway
{
    public string Key => "fake";
    public string Name => "Fake Pay";
    public bool IsEnabled { get; set; } = true;
    public HashSet<string> Currencies { get; } = ["IRR", "EUR", "USD"];
    public OnlineShop.Application.Payments.GatewayStartResult? StartAnswer { get; set; }
    public OnlineShop.Application.Payments.GatewayVerifyResult VerifyAnswer { get; set; } = new(OnlineShop.Application.Payments.GatewayOutcome.Paid, "TX-1", "6037-99**-****-1234");
    public bool ThrowOnVerify { get; set; }
    public bool CanRefund { get; set; } = true;
    public OnlineShop.Application.Payments.GatewayRefundResult RefundAnswer { get; set; } = new(OnlineShop.Application.Payments.RefundOutcome.Refunded, "RF-1");
    public List<OnlineShop.Application.Payments.GatewayRefundRequest> Refunded { get; } = [];

    public Task<OnlineShop.Application.Payments.GatewayRefundResult> RefundAsync(
        OnlineShop.Application.Payments.GatewayRefundRequest request, CancellationToken cancellationToken = default)
    {
        Refunded.Add(request);
        return Task.FromResult(RefundAnswer);
    }
    public List<OnlineShop.Application.Payments.GatewayStartRequest> Started { get; } = [];
    public List<OnlineShop.Application.Payments.GatewayVerifyRequest> Verified { get; } = [];

    public bool Supports(string currency) => Currencies.Contains(currency);

    public Task<OnlineShop.Application.Payments.GatewayStartResult> StartAsync(
        OnlineShop.Application.Payments.GatewayStartRequest request, CancellationToken cancellationToken = default)
    {
        Started.Add(request);
        return Task.FromResult(StartAnswer ?? OnlineShop.Application.Payments.GatewayStartResult.Started(
            $"AUTH-{Started.Count}", OnlineShop.Application.Payments.PaymentRedirect.Get($"https://pay.test/{Started.Count}")));
    }

    public Task<OnlineShop.Application.Payments.GatewayVerifyResult> VerifyAsync(
        OnlineShop.Application.Payments.GatewayVerifyRequest request, CancellationToken cancellationToken = default)
    {
        Verified.Add(request);
        if (ThrowOnVerify)
            throw new HttpRequestException("gateway down");
        return Task.FromResult(VerifyAnswer);
    }
}

/// <summary>Records notifications instead of sending them; answers per endpoint as told (Sent by default).</summary>
internal sealed class FakeWebPushSender : OnlineShop.Application.Notifications.IWebPushSender
{
    public bool IsEnabled { get; set; } = true;
    public string? PublicKey => IsEnabled ? "BPublicKey" : null;
    public List<(OnlineShop.Application.Notifications.PushTarget Target, OnlineShop.Application.Notifications.PushMessage Message)> Sent { get; } = [];
    public Dictionary<string, OnlineShop.Application.Notifications.PushResult> Answers { get; } = [];
    public HashSet<string> Throwing { get; } = [];

    public Task<OnlineShop.Application.Notifications.PushResult> SendAsync(
        OnlineShop.Application.Notifications.PushTarget target, OnlineShop.Application.Notifications.PushMessage message, CancellationToken cancellationToken = default)
    {
        if (Throwing.Contains(target.Endpoint))
            throw new HttpRequestException("push service down");
        Sent.Add((target, message));
        return Task.FromResult(Answers.GetValueOrDefault(target.Endpoint, OnlineShop.Application.Notifications.PushResult.Sent));
    }
}
