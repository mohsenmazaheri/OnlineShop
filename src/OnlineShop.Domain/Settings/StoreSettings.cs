using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Settings;

/// <summary>
/// What the shop's admin sets in the panel (a single row; the defaults apply until it is saved once). It can only
/// narrow what the deployment configured: a sign-in method, gateway or SMS that is not configured stays off, and keys
/// never live here.
/// </summary>
public sealed class StoreSettings : BaseEntity
{
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 256;
    public const int PhoneMaxLength = 32;
    public const int AddressMaxLength = 500;
    public const int TimeZoneMaxLength = 64;
    public const int KeysMaxLength = 500;

    /// <summary>The shop's name; null = the configured <c>Store:Name</c>.</summary>
    public string? Name { get; set; }

    /// <summary>Contact details shown on the storefront.</summary>
    public string? ContactEmail { get; set; }
    public string? ContactPhone { get; set; }
    public string? Address { get; set; }

    /// <summary>IANA time zone of the shop's days (dashboard, accounting dates); null = UTC.</summary>
    public string? TimeZone { get; set; }

    public bool EmailSignUp { get; set; } = true;
    public bool PhoneSignUp { get; set; } = true;
    public bool GuestCheckout { get; set; } = true;
    public bool SmsEnabled { get; set; } = true;

    /// <summary>Email the contact address about new orders, online payments and return requests; on by default.</summary>
    public bool OrderAlerts { get; set; } = true;

    /// <summary>Ask visitors for consent before optional cookies and tags (the EU's cookie banner); off by default.</summary>
    public bool CookieConsent { get; set; }

    /// <summary>Marketing tags (loaded in the storefront only after consent): Google Tag Manager container (GTM-…).</summary>
    public string? GtmId { get; set; }

    /// <summary>Google Analytics 4 measurement id (G-…), used when there is no GTM container.</summary>
    public string? Ga4Id { get; set; }

    /// <summary>Meta (Facebook) Pixel id (digits).</summary>
    public string? MetaPixelId { get; set; }

    /// <summary>Address of the shop's Matomo (https, ending in /) and its site id.</summary>
    public string? MatomoUrl { get; set; }

    public string? MatomoSiteId { get; set; }

    /// <summary>Site verification codes (the content of their meta tags): Google Search Console and Bing Webmaster Tools.</summary>
    public string? GoogleSiteVerification { get; set; }

    public string? BingSiteVerification { get; set; }

    /// <summary>Configured external sign-in providers the admin turned off (comma-separated slugs).</summary>
    public string DisabledLogins { get; set; } = string.Empty;

    /// <summary>Configured payment gateways the admin turned off (comma-separated keys).</summary>
    public string DisabledGateways { get; set; } = string.Empty;

    /// <summary>Product feeds (Google, Meta, Torob, Emalls) the admin turned off (comma-separated keys).</summary>
    public string DisabledFeeds { get; set; } = string.Empty;
}
