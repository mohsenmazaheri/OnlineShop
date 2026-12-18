using System.Text.RegularExpressions;
using FluentValidation;

namespace OnlineShop.Application.Settings;

/// <summary>
/// The shop's marketing tags. The storefront loads them only after the visitor's consent where the shop asks for it
/// (Google Consent Mode v2), and its CSP allows only the hosts of the tags that are set. Ids, not secrets.
/// </summary>
public sealed record MarketingTags(string? GtmId, string? Ga4Id, string? MetaPixelId, string? MatomoUrl, string? MatomoSiteId)
{
    public static MarketingTags None { get; } = new(null, null, null, null, null);
}

/// <summary>Error codes of the marketing tags page (translated by the web app under <c>admin.settingsErrors</c>).</summary>
public static class MarketingTagErrors
{
    public const string GtmInvalid = "settings.tag_gtm_invalid";
    public const string Ga4Invalid = "settings.tag_ga4_invalid";
    public const string PixelInvalid = "settings.tag_pixel_invalid";
    public const string MatomoUrlInvalid = "settings.tag_matomo_url_invalid";
    public const string MatomoSiteInvalid = "settings.tag_matomo_site_invalid";
}

/// <summary>What each id looks like; the web checks the same before putting one into a script.</summary>
public static partial class MarketingTagRules
{
    public const int MatomoUrlMaxLength = 200;

    /// <summary>A Google Tag Manager container id (GTM-…); null counts as valid (no tag).</summary>
    public static bool IsGtm(string? id) => id is null || Gtm().IsMatch(id);

    public static bool IsGa4(string? id) => id is null || Ga4().IsMatch(id);

    public static bool IsPixel(string? id) => id is null || Pixel().IsMatch(id);

    public static bool IsMatomoSite(string? id) => id is null || MatomoSite().IsMatch(id);

    /// <summary>An https address of a Matomo installation: no query, fragment, user info or port, ending in "/".</summary>
    public static bool IsMatomoUrl(string? url) =>
        url is null
        || (url.Length <= MatomoUrlMaxLength
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            && url.EndsWith('/'));

    /// <summary>Trimmed, empty as null, ids upper-case, a Matomo address with its closing "/".</summary>
    public static MarketingTags Normalize(MarketingTags tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var matomo = Clean(tags.MatomoUrl);
        if (matomo is not null && !matomo.EndsWith('/')) matomo += "/";
        return new MarketingTags(Clean(tags.GtmId)?.ToUpperInvariant(), Clean(tags.Ga4Id)?.ToUpperInvariant(), Clean(tags.MetaPixelId), matomo, Clean(tags.MatomoSiteId));
    }

    [GeneratedRegex("^GTM-[A-Z0-9]{4,12}$")]
    private static partial Regex Gtm();

    [GeneratedRegex("^G-[A-Z0-9]{4,15}$")]
    private static partial Regex Ga4();

    [GeneratedRegex("^[0-9]{6,20}$")]
    private static partial Regex Pixel();

    [GeneratedRegex("^[0-9]{1,6}$")]
    private static partial Regex MatomoSite();
}

/// <summary>Checks the normalized tags (see <see cref="MarketingTagRules.Normalize"/>); Matomo needs both fields.</summary>
public sealed class MarketingTagsValidator : AbstractValidator<MarketingTags>
{
    public MarketingTagsValidator()
    {
        RuleFor(t => t.GtmId).Must(id => MarketingTagRules.IsGtm(Normalized(id, upper: true))).WithErrorCode(MarketingTagErrors.GtmInvalid);
        RuleFor(t => t.Ga4Id).Must(id => MarketingTagRules.IsGa4(Normalized(id, upper: true))).WithErrorCode(MarketingTagErrors.Ga4Invalid);
        RuleFor(t => t.MetaPixelId).Must(id => MarketingTagRules.IsPixel(Normalized(id))).WithErrorCode(MarketingTagErrors.PixelInvalid);
        RuleFor(t => t.MatomoUrl).Must(url => MarketingTagRules.IsMatomoUrl(MarketingTagRules.Normalize(new MarketingTags(null, null, null, url, null)).MatomoUrl))
            .WithErrorCode(MarketingTagErrors.MatomoUrlInvalid);
        RuleFor(t => t.MatomoSiteId).Must(id => MarketingTagRules.IsMatomoSite(Normalized(id))).WithErrorCode(MarketingTagErrors.MatomoSiteInvalid);
        RuleFor(t => t).Must(t => string.IsNullOrWhiteSpace(t.MatomoUrl) == string.IsNullOrWhiteSpace(t.MatomoSiteId))
            .OverridePropertyName(nameof(MarketingTags.MatomoSiteId)).WithErrorCode(MarketingTagErrors.MatomoSiteInvalid);
    }

    private static string? Normalized(string? value, bool upper = false) =>
        string.IsNullOrWhiteSpace(value) ? null : upper ? value.Trim().ToUpperInvariant() : value.Trim();
}
