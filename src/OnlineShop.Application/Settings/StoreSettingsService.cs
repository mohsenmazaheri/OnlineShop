using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Common;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Payments;
using StoreSettingsRow = OnlineShop.Domain.Settings.StoreSettings;

namespace OnlineShop.Application.Settings;

/// <summary>Error codes of the store settings page (translated by the web app under <c>admin.settingsErrors</c>).</summary>
public static class StoreSettingsErrors
{
    public const string NameTooLong = "settings.name_too_long";
    public const string EmailInvalid = "settings.email_invalid";
    public const string PhoneInvalid = "settings.phone_invalid";
    public const string AddressTooLong = "settings.address_too_long";
    public const string TimeZoneInvalid = "settings.time_zone_invalid";
    public const string KeysInvalid = "settings.keys_invalid";
}

/// <summary>A switch for something the deployment configured (a sign-in provider or payment gateway).</summary>
public sealed record SettingSwitch(string Key, string Name, bool On);

/// <summary>
/// A method the admin can turn off. <c>Available</c> = the configuration allows it (else it stays off whatever
/// <c>On</c> says).
/// </summary>
public sealed record MethodSwitch(bool On, bool Available);

/// <summary>The settings page: the admin's values and, for each switch, whether the deployment offers it at all.</summary>
public sealed record StoreSettingsView(
    string? Name,
    string ConfiguredName,
    string? ContactEmail,
    string? ContactPhone,
    string? Address,
    string? TimeZone,
    MethodSwitch EmailSignUp,
    MethodSwitch PhoneSignUp,
    MethodSwitch GuestCheckout,
    MethodSwitch Sms,
    IReadOnlyList<SettingSwitch> Logins,
    IReadOnlyList<SettingSwitch> Gateways,
    bool CookieConsent,
    bool OrderAlerts);

/// <summary>Contact details as the storefront shows them (each null when not set).</summary>
public sealed record StoreContact(string? Email, string? Phone, string? Address);

/// <summary>Empty texts clear a value (the name falls back to the configured one); the lists name what is turned off.</summary>
public sealed record SaveStoreSettingsRequest(
    string? Name,
    string? ContactEmail,
    string? ContactPhone,
    string? Address,
    string? TimeZone,
    bool EmailSignUp,
    bool PhoneSignUp,
    bool GuestCheckout,
    bool Sms,
    IReadOnlyList<string>? LoginsOff,
    IReadOnlyList<string>? GatewaysOff,
    bool CookieConsent = false,
    bool OrderAlerts = true);

public sealed partial class SaveStoreSettingsRequestValidator : AbstractValidator<SaveStoreSettingsRequest>
{
    public SaveStoreSettingsRequestValidator()
    {
        RuleFor(r => r.Name).MaximumLength(StoreSettingsRow.NameMaxLength).WithErrorCode(StoreSettingsErrors.NameTooLong);
        RuleFor(r => r.ContactEmail)
            .Must(e => string.IsNullOrWhiteSpace(e) || (e.Trim().Length <= StoreSettingsRow.EmailMaxLength && Email().IsMatch(e.Trim())))
            .WithErrorCode(StoreSettingsErrors.EmailInvalid);
        RuleFor(r => r.ContactPhone)
            .Must(p => string.IsNullOrWhiteSpace(p) || Phone().IsMatch(p.Trim()))
            .WithErrorCode(StoreSettingsErrors.PhoneInvalid);
        RuleFor(r => r.Address).MaximumLength(StoreSettingsRow.AddressMaxLength).WithErrorCode(StoreSettingsErrors.AddressTooLong);
        RuleFor(r => r.TimeZone)
            .Must(z => string.IsNullOrWhiteSpace(z) || (z.Length <= StoreSettingsRow.TimeZoneMaxLength && StoreTime.Find(z.Trim()) is not null))
            .WithErrorCode(StoreSettingsErrors.TimeZoneInvalid);
        RuleFor(r => r.LoginsOff).Must(Keys).WithErrorCode(StoreSettingsErrors.KeysInvalid);
        RuleFor(r => r.GatewaysOff).Must(Keys).WithErrorCode(StoreSettingsErrors.KeysInvalid);
    }

    private static bool Keys(IReadOnlyList<string>? keys) =>
        keys is null || (keys.Count <= 20 && keys.All(k => k is not null && Key().IsMatch(k)));

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex Email();

    // Digits with the usual separators and an optional leading +: a contact number to show, not an account.
    [GeneratedRegex(@"^\+?[0-9][0-9 ()\-]{2,30}$")]
    private static partial Regex Phone();

    [GeneratedRegex("^[a-z0-9_-]{1,40}$")]
    private static partial Regex Key();
}

/// <summary>Reads and saves the store settings row and keeps <see cref="IStoreSettings"/> in step with it.</summary>
public sealed class StoreSettingsService(
    IApplicationDbContext db,
    IStoreSettings settings,
    IOptions<StoreOptions> store,
    IOptions<AuthOptions> auth,
    ISmsCapability sms,
    IExternalLoginProviders logins,
    IEnumerable<IPaymentGateway> gateways)
{
    /// <summary>Reads the saved row into <see cref="IStoreSettings"/> (start-up, every minute, after a save).</summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var row = await db.StoreSettings.AsNoTracking().OrderBy(s => s.CreatedUtc).FirstOrDefaultAsync(cancellationToken);
        settings.Update(row is null ? StoreSettingsValues.Defaults : Values(row));
    }

    /// <summary>The settings as saved, with what the configuration allows (the ceiling of each switch).</summary>
    public async Task<StoreSettingsView> GetAsync(CancellationToken cancellationToken = default)
    {
        await LoadAsync(cancellationToken);
        return View();
    }

    /// <summary>Saves the settings and refreshes the shared <see cref="IStoreSettings"/> at once.</summary>
    public async Task<StoreSettingsView> SaveAsync(SaveStoreSettingsRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var row = await db.StoreSettings.OrderBy(s => s.CreatedUtc).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            row = new StoreSettingsRow();
            db.StoreSettings.Add(row);
        }

        row.Name = Text(request.Name);
        row.ContactEmail = Text(request.ContactEmail);
        row.ContactPhone = Text(request.ContactPhone);
        row.Address = Text(request.Address);
        row.TimeZone = Text(request.TimeZone);
        row.EmailSignUp = request.EmailSignUp;
        row.PhoneSignUp = request.PhoneSignUp;
        row.GuestCheckout = request.GuestCheckout;
        row.SmsEnabled = request.Sms;
        row.DisabledLogins = Join(request.LoginsOff);
        row.DisabledGateways = Join(request.GatewaysOff);
        row.CookieConsent = request.CookieConsent;
        row.OrderAlerts = request.OrderAlerts;
        await db.SaveChangesAsync(cancellationToken);

        settings.Update(Values(row));
        return View();
    }

    /// <summary>The marketing tags as saved.</summary>
    public async Task<MarketingTags> GetTagsAsync(CancellationToken cancellationToken = default)
    {
        await LoadAsync(cancellationToken);
        return settings.Values.MarketingTags;
    }

    /// <summary>Saves the marketing tags (checked by <see cref="MarketingTagsValidator"/>); in effect at once.</summary>
    public async Task<MarketingTags> SaveTagsAsync(MarketingTags tags, CancellationToken cancellationToken = default)
    {
        var clean = MarketingTagRules.Normalize(tags);
        var row = await db.StoreSettings.OrderBy(s => s.CreatedUtc).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            row = new StoreSettingsRow();
            db.StoreSettings.Add(row);
        }
        row.GtmId = clean.GtmId;
        row.Ga4Id = clean.Ga4Id;
        row.MetaPixelId = clean.MetaPixelId;
        row.MatomoUrl = clean.MatomoUrl;
        row.MatomoSiteId = clean.MatomoSiteId;
        await db.SaveChangesAsync(cancellationToken);
        settings.Update(Values(row));
        return settings.Values.MarketingTags;
    }

    /// <summary>The site verification codes as saved.</summary>
    public async Task<SiteVerification> GetVerificationAsync(CancellationToken cancellationToken = default)
    {
        await LoadAsync(cancellationToken);
        return settings.Values.SiteVerification;
    }

    /// <summary>Saves the site verification codes (checked by <see cref="SiteVerificationValidator"/>); in effect at once.</summary>
    public async Task<SiteVerification> SaveVerificationAsync(SiteVerification codes, CancellationToken cancellationToken = default)
    {
        var clean = SiteVerificationRules.Normalize(codes);
        var row = await db.StoreSettings.OrderBy(s => s.CreatedUtc).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            row = new StoreSettingsRow();
            db.StoreSettings.Add(row);
        }
        row.GoogleSiteVerification = clean.Google;
        row.BingSiteVerification = clean.Bing;
        await db.SaveChangesAsync(cancellationToken);
        settings.Update(Values(row));
        return settings.Values.SiteVerification;
    }

    /// <summary>Turns the product feeds with these keys off and every other one on; in effect at once.</summary>
    public async Task SaveFeedsAsync(IReadOnlyList<string> off, CancellationToken cancellationToken = default)
    {
        var row = await db.StoreSettings.OrderBy(s => s.CreatedUtc).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            row = new StoreSettingsRow();
            db.StoreSettings.Add(row);
        }
        row.DisabledFeeds = Join(off);
        await db.SaveChangesAsync(cancellationToken);
        settings.Update(Values(row));
    }

    /// <summary>The contact details the storefront shows.</summary>
    public StoreContact Contact()
    {
        var values = settings.Values;
        return new StoreContact(values.ContactEmail, values.ContactPhone, values.Address);
    }

    private StoreSettingsView View()
    {
        var values = settings.Values;
        var configuredLogins = logins.Configured;
        return new StoreSettingsView(
            values.Name, store.Value.Name, values.ContactEmail, values.ContactPhone, values.Address, values.TimeZone,
            new MethodSwitch(values.EmailSignUp, auth.Value.EmailSignUp),
            new MethodSwitch(values.PhoneSignUp, auth.Value.PhoneSignUp && sms.IsConfigured),
            new MethodSwitch(values.GuestCheckout, store.Value.GuestCheckout),
            new MethodSwitch(values.SmsEnabled, sms.IsConfigured),
            configuredLogins.Select(p => new SettingSwitch(p, p, settings.LoginOn(p))).ToList(),
            gateways.Where(g => g.IsEnabled).Select(g => new SettingSwitch(g.Key, g.Name, settings.GatewayOn(g.Key))).ToList(),
            values.CookieConsent,
            values.OrderAlerts);
    }

    private static StoreSettingsValues Values(StoreSettingsRow row) =>
        new(row.Name, row.ContactEmail, row.ContactPhone, row.Address, row.TimeZone, row.EmailSignUp, row.PhoneSignUp, row.GuestCheckout, row.SmsEnabled,
            Split(row.DisabledLogins), Split(row.DisabledGateways), row.CookieConsent,
            new MarketingTags(row.GtmId, row.Ga4Id, row.MetaPixelId, row.MatomoUrl, row.MatomoSiteId), Split(row.DisabledFeeds),
            new SiteVerification(row.GoogleSiteVerification, row.BingSiteVerification), row.OrderAlerts);

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Join(IReadOnlyList<string>? keys) =>
        keys is null ? string.Empty : string.Join(',', keys.Select(k => k.Trim()).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    private static string[] Split(string keys) =>
        keys.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
