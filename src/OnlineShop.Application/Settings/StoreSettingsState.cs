using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Settings;

/// <summary>What the admin saved (nulls and <c>true</c>s change nothing); see <see cref="Domain.Settings.StoreSettings"/>.</summary>
public sealed record StoreSettingsValues(
    string? Name,
    string? ContactEmail,
    string? ContactPhone,
    string? Address,
    string? TimeZone,
    bool EmailSignUp,
    bool PhoneSignUp,
    bool GuestCheckout,
    bool SmsEnabled,
    IReadOnlyList<string> DisabledLogins,
    IReadOnlyList<string> DisabledGateways,
    bool CookieConsent = false,
    MarketingTags? Tags = null,
    IReadOnlyList<string>? FeedsOff = null,
    SiteVerification? Verification = null,
    bool OrderAlerts = true)
{
    /// <summary>The product feeds the admin turned off (all are on until then).</summary>
    public IReadOnlyList<string> DisabledFeeds => FeedsOff ?? [];

    /// <summary>The marketing tags (none until the admin sets some).</summary>
    public MarketingTags MarketingTags => Tags ?? MarketingTags.None;

    /// <summary>The Search Console and Bing codes (none until the admin sets them).</summary>
    public SiteVerification SiteVerification => Verification ?? SiteVerification.None;

    public static StoreSettingsValues Defaults { get; } = new(null, null, null, null, null, true, true, true, true, [], []);
}

/// <summary>
/// The store settings in effect: the configuration narrowed by what the admin saved. Kept in memory (read on every
/// request, also by synchronous checks such as <c>ISmsCapability.IsEnabled</c>); <see cref="StoreSettingsService"/>
/// loads it at start-up, every minute and after each save.
/// </summary>
public interface IStoreSettings
{
    StoreSettingsValues Values { get; }

    /// <summary>The shop's name (the admin's, else <c>Store:Name</c>).</summary>
    string Name { get; }

    /// <summary>The shop's time zone (UTC until the admin chooses one).</summary>
    TimeZoneInfo TimeZone { get; }

    bool EmailSignUp { get; }

    /// <summary>Phone sign-up as allowed by the configuration and the admin; callers still need SMS to be on.</summary>
    bool PhoneSignUp { get; }

    /// <summary>Guest checkout as allowed by the configuration and the admin.</summary>
    bool GuestCheckout { get; }

    /// <summary>The admin has not turned this gateway off (whether it is configured is the gateway's own business).</summary>
    bool GatewayOn(string key);

    /// <summary>The admin has not turned this external login off.</summary>
    bool LoginOn(string provider);

    /// <summary>Whether a product feed answers (<c>Feeds.FeedKeys</c>); all are on until the admin turns one off.</summary>
    bool FeedOn(string key);

    /// <summary>Replaces the snapshot after a load or a save.</summary>
    void Update(StoreSettingsValues values);
}

/// <summary>
/// The singleton <see cref="IStoreSettings"/>: an immutable snapshot swapped in whole when the settings are loaded or
/// saved, so readers never see half of a change. The configuration is the ceiling of every switch.
/// </summary>
public sealed class StoreSettingsState(IOptions<StoreOptions> store, IOptions<AuthOptions> auth) : IStoreSettings
{
    private sealed record Snapshot(StoreSettingsValues Values, TimeZoneInfo Zone);

    private volatile Snapshot _current = new(StoreSettingsValues.Defaults, TimeZoneInfo.Utc);

    public StoreSettingsValues Values => _current.Values;

    public string Name => _current.Values.Name ?? store.Value.Name;

    public TimeZoneInfo TimeZone => _current.Zone;

    public bool EmailSignUp => auth.Value.EmailSignUp && _current.Values.EmailSignUp;

    public bool PhoneSignUp => auth.Value.PhoneSignUp && _current.Values.PhoneSignUp;

    public bool GuestCheckout => store.Value.GuestCheckout && _current.Values.GuestCheckout;

    public bool GatewayOn(string key) => !_current.Values.DisabledGateways.Contains(key, StringComparer.Ordinal);

    public bool LoginOn(string provider) => !_current.Values.DisabledLogins.Contains(provider, StringComparer.Ordinal);

    public bool FeedOn(string key) => !_current.Values.DisabledFeeds.Contains(key, StringComparer.Ordinal);

    public void Update(StoreSettingsValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _current = new Snapshot(values, StoreTime.Find(values.TimeZone) ?? TimeZoneInfo.Utc);
    }
}

/// <summary>Days as the shop sees them: dates in its time zone (the dashboard, accounting dates and "today").</summary>
public sealed class StoreTime(TimeProvider clock, IStoreSettings settings)
{
    /// <summary>The time zone with this IANA (or Windows) id, or null when the system does not know it.</summary>
    public static TimeZoneInfo? Find(string? id) =>
        !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;

    /// <summary>The shop's date of a UTC moment.</summary>
    public static DateOnly DateOf(DateTime utc, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(LocalOf(utc, zone));

    /// <summary>The shop's clock at a UTC moment.</summary>
    public static DateTime LocalOf(DateTime utc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    /// <summary>The UTC moment a shop day starts.</summary>
    public static DateTime StartUtc(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // A midnight skipped by a clock change starts the day at the first time that exists.
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    /// <summary>Today in the shop's time zone.</summary>
    public DateOnly Today => DateOf(clock.GetUtcNow().UtcDateTime, settings.TimeZone);

    public DateOnly DateOf(DateTime utc) => DateOf(utc, settings.TimeZone);

    public DateTime StartUtc(DateOnly day) => StartUtc(day, settings.TimeZone);
}
