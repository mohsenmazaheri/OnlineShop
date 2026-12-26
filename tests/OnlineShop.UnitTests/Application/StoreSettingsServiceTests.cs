using FluentValidation.TestHelper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Settings;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class StoreSettingsServiceTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();
    private readonly StoreOptions _store = new() { Name = "Configured Shop" };
    private readonly AuthOptions _auth = new() { EmailSignUp = true, PhoneSignUp = true };
    private readonly FakePaymentGateway _gateway = new();
    private readonly FakePaymentGateway _offline = new() { IsEnabled = false };

    public void Dispose() => _database.Dispose();

    private sealed class Providers(params string[] configured) : IExternalLoginProviders
    {
        public IReadOnlyList<string> Configured => configured;
        public IReadOnlyList<string> Enabled => configured;
    }

    private StoreSettingsService Service(AppDbContext db, IStoreSettings settings, bool smsConfigured = true) =>
        new(db, settings, Options.Create(_store), Options.Create(_auth), new FixedSmsCapability(smsConfigured), new Providers(ExternalProviders.Google),
            [_gateway, _offline]);

    private static SaveStoreSettingsRequest Request(string? name = null, string? timeZone = null) =>
        new(name, " shop@example.com ", "+98 21 1234-5678", "Tehran, Valiasr St.", timeZone, true, true, true, true, null, null);

    [Fact]
    public async Task Until_saved_everything_the_configuration_offers_is_on()
    {
        await using var db = _database.CreateContext();
        var settings = TestStoreSettings.For(_store, _auth);

        var view = await Service(db, settings, smsConfigured: false).GetAsync();

        Assert.Equal((null, "Configured Shop", null), (view.Name, view.ConfiguredName, view.TimeZone));
        Assert.Equal(new MethodSwitch(true, true), view.EmailSignUp);
        // Phone sign-up needs SMS, and SMS needs a provider.
        Assert.Equal(new MethodSwitch(true, false), view.PhoneSignUp);
        Assert.Equal(new MethodSwitch(true, false), view.Sms);
        Assert.Equal([new SettingSwitch(ExternalProviders.Google, ExternalProviders.Google, true)], view.Logins);
        // Only configured gateways are listed.
        Assert.Equal([new SettingSwitch("fake", "Fake Pay", true)], view.Gateways);
        Assert.Equal("Configured Shop", settings.Name);
        Assert.Equal(TimeZoneInfo.Utc, settings.TimeZone);
    }

    [Fact]
    public async Task Saving_narrows_what_is_offered_at_once_and_after_a_restart()
    {
        await using (var db = _database.CreateContext())
        {
            var settings = TestStoreSettings.For(_store, _auth);
            var request = Request(" My Shop ", "Asia/Tehran") with
            {
                EmailSignUp = false, GuestCheckout = false, Sms = false, LoginsOff = [ExternalProviders.Google, ExternalProviders.Google], GatewaysOff = ["fake"],
                CookieConsent = true,
            };

            var view = await Service(db, settings).SaveAsync(request);

            Assert.Equal(("My Shop", "shop@example.com", "Asia/Tehran"), (view.Name, view.ContactEmail, view.TimeZone));
            Assert.False(view.EmailSignUp.On);
            Assert.False(Assert.Single(view.Gateways).On);
            Assert.Equal(("My Shop", false, false, true), (settings.Name, settings.EmailSignUp, settings.GuestCheckout, settings.PhoneSignUp));
            Assert.False(settings.GatewayOn("fake"));
            Assert.False(settings.LoginOn(ExternalProviders.Google));
            Assert.True(settings.LoginOn(ExternalProviders.Facebook));
            Assert.Equal(3.5, settings.TimeZone.BaseUtcOffset.TotalHours);
            Assert.True(view.CookieConsent && settings.Values.CookieConsent);
        }

        await using (var db = _database.CreateContext())
        {
            // A new process reads the same row.
            var restarted = TestStoreSettings.For(_store, _auth);
            await Service(db, restarted).LoadAsync();
            Assert.Equal(("My Shop", false, ExternalProviders.Google), (restarted.Name, restarted.Values.SmsEnabled, Assert.Single(restarted.Values.DisabledLogins)));
            Assert.Equal(new StoreContact("shop@example.com", "+98 21 1234-5678", "Tehran, Valiasr St."), Service(db, restarted).Contact());

            // Saving again keeps one row; empty texts fall back to the configuration.
            await Service(db, restarted).SaveAsync(Request("  ") with { ContactEmail = "" });
            Assert.Equal(1, await db.StoreSettings.CountAsync());
            Assert.Equal(("Configured Shop", (string?)null), (restarted.Name, restarted.Values.ContactEmail));
            Assert.True(restarted.GatewayOn("fake"));
        }
    }

    [Fact]
    public async Task The_worker_reloads_the_row_and_survives_failures()
    {
        await using (var db = _database.CreateContext())
        {
            db.StoreSettings.Add(new OnlineShop.Domain.Settings.StoreSettings { Name = "Saved elsewhere" });
            await db.SaveChangesAsync();
        }
        var settings = TestStoreSettings.For(_store, _auth);
        var services = new ServiceCollection();
        services.AddScoped(_ => _database.CreateContext());
        services.AddScoped(sp => Service(sp.GetRequiredService<AppDbContext>(), settings));
        await using var provider = services.BuildServiceProvider();

        Assert.True(await new StoreSettingsWorker(provider.GetRequiredService<IServiceScopeFactory>(), _database.Clock, NullLogger<StoreSettingsWorker>.Instance)
            .RunOnceAsync(CancellationToken.None));
        Assert.Equal("Saved elsewhere", settings.Name);

        // Nothing to read with: logged, and the values in memory stay.
        await using var empty = new ServiceCollection().BuildServiceProvider();
        Assert.False(await new StoreSettingsWorker(empty.GetRequiredService<IServiceScopeFactory>(), _database.Clock, NullLogger<StoreSettingsWorker>.Instance)
            .RunOnceAsync(CancellationToken.None));
        Assert.Equal("Saved elsewhere", settings.Name);
    }

    [Fact]
    public void The_configuration_wins_over_a_switch_left_on()
    {
        var settings = TestStoreSettings.For(new StoreOptions { GuestCheckout = false }, new AuthOptions { EmailSignUp = false, PhoneSignUp = false });
        Assert.Equal((false, false, false), (settings.EmailSignUp, settings.PhoneSignUp, settings.GuestCheckout));
    }

    [Fact]
    public void Only_valid_contact_details_time_zones_and_keys_are_saved()
    {
        var validator = new SaveStoreSettingsRequestValidator();
        validator.TestValidate(Request()).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(Request() with { ContactEmail = null, ContactPhone = "", TimeZone = "Europe/Berlin" }).ShouldNotHaveAnyValidationErrors();

        validator.TestValidate(Request(new string('a', 101))).ShouldHaveValidationErrorFor(r => r.Name).WithErrorCode(StoreSettingsErrors.NameTooLong);
        validator.TestValidate(Request() with { ContactEmail = "shop" }).ShouldHaveValidationErrorFor(r => r.ContactEmail).WithErrorCode(StoreSettingsErrors.EmailInvalid);
        validator.TestValidate(Request() with { ContactPhone = "call us" }).ShouldHaveValidationErrorFor(r => r.ContactPhone).WithErrorCode(StoreSettingsErrors.PhoneInvalid);
        validator.TestValidate(Request() with { Address = new string('a', 501) }).ShouldHaveValidationErrorFor(r => r.Address).WithErrorCode(StoreSettingsErrors.AddressTooLong);
        validator.TestValidate(Request(timeZone: "Mars/Olympus")).ShouldHaveValidationErrorFor(r => r.TimeZone).WithErrorCode(StoreSettingsErrors.TimeZoneInvalid);
        validator.TestValidate(Request() with { GatewaysOff = ["Fake Pay"] }).ShouldHaveValidationErrorFor(r => r.GatewaysOff).WithErrorCode(StoreSettingsErrors.KeysInvalid);
    }

    [Fact]
    public async Task Marketing_tags_are_saved_normalized_and_in_effect_at_once()
    {
        await using var db = _database.CreateContext();
        var settings = TestStoreSettings.For(_store, _auth);
        Assert.Equal(MarketingTags.None, await Service(db, settings).GetTagsAsync());

        var saved = await Service(db, settings).SaveTagsAsync(new MarketingTags(" gtm-ab12cd ", null, "1234567", "https://stats.shop.test", "2"));
        Assert.Equal(new MarketingTags("GTM-AB12CD", null, "1234567", "https://stats.shop.test/", "2"), saved);
        Assert.Equal(saved, settings.Values.MarketingTags);

        // Saving the other settings keeps the tags.
        await Service(db, settings).SaveAsync(Request("Shop"));
        Assert.Equal(saved, settings.Values.MarketingTags);
    }

    [Fact]
    public async Task Site_verification_codes_are_saved_from_a_code_or_a_pasted_meta_tag()
    {
        await using var db = _database.CreateContext();
        var settings = TestStoreSettings.For(_store, _auth);
        Assert.Equal(SiteVerification.None, await Service(db, settings).GetVerificationAsync());

        var saved = await Service(db, settings).SaveVerificationAsync(new SiteVerification(
            """ <meta name="google-site-verification" content="Ab_12-cdEFgh34ijKL56mnOP" /> """, " 0123456789ABCDEF0123456789ABCDEF "));
        Assert.Equal(new SiteVerification("Ab_12-cdEFgh34ijKL56mnOP", "0123456789ABCDEF0123456789ABCDEF"), saved);
        Assert.Equal(saved, settings.Values.SiteVerification);
        await Service(db, settings).SaveTagsAsync(MarketingTags.None);
        Assert.Equal(saved, settings.Values.SiteVerification);

        Assert.Equal(SiteVerification.None, await Service(db, settings).SaveVerificationAsync(new SiteVerification(" ", null)));

        var validator = new SiteVerificationValidator();
        validator.TestValidate(new SiteVerification("""<meta name="msvalidate.01" content="0123456789ABCDEF">""", "abcdefgh12")).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(SiteVerification.None).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(new SiteVerification("\"><script>", null)).ShouldHaveValidationErrorFor(v => v.Google).WithErrorCode(SiteVerificationErrors.GoogleInvalid);
        validator.TestValidate(new SiteVerification(null, "short")).ShouldHaveValidationErrorFor(v => v.Bing).WithErrorCode(SiteVerificationErrors.BingInvalid);
        validator.TestValidate(new SiteVerification(null, new string('a', 101))).ShouldHaveValidationErrorFor(v => v.Bing).WithErrorCode(SiteVerificationErrors.BingInvalid);
    }
}

public sealed class StoreTimeTests
{
    [Fact]
    public void Days_are_the_shops_days()
    {
        var tehran = StoreTime.Find("Asia/Tehran")!;
        // 21:00 UTC is already the next morning in Tehran (UTC+3:30).
        Assert.Equal(new DateOnly(2026, 12, 16), StoreTime.DateOf(new DateTime(2026, 12, 15, 21, 0, 0, DateTimeKind.Utc), tehran));
        Assert.Equal(new DateTime(2026, 12, 15, 20, 30, 0, DateTimeKind.Utc), StoreTime.StartUtc(new DateOnly(2026, 12, 16), tehran));
        Assert.Equal(new DateTime(2026, 12, 16, 0, 30, 0), StoreTime.LocalOf(new DateTime(2026, 12, 15, 21, 0, 0), tehran));
        Assert.Null(StoreTime.Find("Mars/Olympus"));
        Assert.Null(StoreTime.Find(null));

        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 21, 0, 0, TimeSpan.Zero));
        var settings = TestStoreSettings.For();
        var time = TestStoreSettings.Time(clock, settings);
        Assert.Equal(new DateOnly(2026, 12, 15), time.Today);
        settings.Update(StoreSettingsValues.Defaults with { TimeZone = "Asia/Tehran" });
        Assert.Equal(new DateOnly(2026, 12, 16), time.Today);
        // Berlin in summer: the day starts at 22:00 UTC the evening before.
        Assert.Equal(new DateTime(2026, 6, 30, 22, 0, 0, DateTimeKind.Utc), StoreTime.StartUtc(new DateOnly(2026, 7, 1), StoreTime.Find("Europe/Berlin")!));
    }
}
