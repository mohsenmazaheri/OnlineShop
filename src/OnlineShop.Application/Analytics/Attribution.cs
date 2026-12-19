using OnlineShop.Domain.Analytics;
using OnlineShop.Domain.Sales;

namespace OnlineShop.Application.Analytics;

/// <summary>One visit's origin as the browser kept it: utm_source/medium/campaign and the referring site's host.</summary>
public sealed record TouchInput(string? Source, string? Medium, string? Campaign, string? Referrer);

/// <summary>
/// The first and the last (non-direct) visit before an order, sent with it. Null where the browser keeps nothing
/// (no consent where the shop asks for it), which the order records as <see cref="TrafficChannel.Unknown"/>.
/// </summary>
public sealed record AttributionInput(TouchInput? First, TouchInput? Last);

/// <summary>A cleaned touch with its channel.</summary>
public sealed record Touch(string? Source, string? Medium, string? Campaign, string? Referrer, TrafficChannel Channel)
{
    /// <summary>A visit with neither campaign nor referring site.</summary>
    public static readonly Touch Direct = new(null, null, null, null, TrafficChannel.Direct);
    /// <summary>Nothing was kept (no consent, or nothing sent): the order stores no origin.</summary>
    public static readonly Touch Unknown = new(null, null, null, null, TrafficChannel.Unknown);
}

/// <summary>
/// Cleans what the browser sent (it is only a hint: never refuses an order, cuts and drops what does not fit) and
/// decides the channel the way analytics tools do: the utm medium first, then the referring site.
/// </summary>
public static class Attribution
{
    public const int MaxLength = 100;

    private static readonly HashSet<string> PaidMedia = new(StringComparer.Ordinal)
        { "cpc", "ppc", "paid", "paidsearch", "paid_search", "paid-search", "paidsocial", "paid_social", "paid-social", "cpm", "cpv", "display", "banner", "retargeting", "ads" };

    private static readonly HashSet<string> EmailMedia = new(StringComparer.Ordinal) { "email", "e-mail", "e_mail", "newsletter", "mail" };

    private static readonly HashSet<string> SocialMedia = new(StringComparer.Ordinal) { "social", "social-media", "social_media", "socialmedia", "sm", "social-network" };

    /// <summary>Host labels of search engines ("google" matches google.com, google.de, …).</summary>
    private static readonly HashSet<string> SearchSites = new(StringComparer.Ordinal)
        { "google", "bing", "yahoo", "duckduckgo", "yandex", "baidu", "ecosia", "qwant", "startpage", "naver", "seznam" };

    /// <summary>Host labels of social networks and messengers.</summary>
    private static readonly HashSet<string> SocialSites = new(StringComparer.Ordinal)
        { "facebook", "instagram", "twitter", "linkedin", "pinterest", "reddit", "youtube", "tiktok", "telegram", "whatsapp", "aparat", "vk", "snapchat", "threads", "rubika", "eitaa", "bale" };

    /// <summary>Whole hosts of social networks that a label does not catch.</summary>
    private static readonly HashSet<string> SocialHosts = new(StringComparer.Ordinal) { "t.co", "x.com", "t.me", "wa.me", "lnkd.in", "fb.me", "m.me" };

    /// <summary>The order's origin from what the browser sent; the shop's own host never counts as a referrer.</summary>
    public static (Touch First, Touch Last) Resolve(AttributionInput? input, string shopHost)
    {
        if (input is null) return (Touch.Unknown, Touch.Unknown);
        var first = Clean(input.First, shopHost) ?? Touch.Direct;
        var last = Clean(input.Last, shopHost) ?? first;
        return (first, last);
    }

    /// <summary>Copies the origin onto a new order.</summary>
    public static void Apply(Order order, AttributionInput? input, string shopHost)
    {
        ArgumentNullException.ThrowIfNull(order);
        var (first, last) = Resolve(input, shopHost);
        (order.FirstSource, order.FirstMedium, order.FirstCampaign, order.FirstReferrer, order.FirstChannel) = (first.Source, first.Medium, first.Campaign, first.Referrer, first.Channel);
        (order.LastSource, order.LastMedium, order.LastCampaign, order.LastReferrer, order.LastChannel) = (last.Source, last.Medium, last.Campaign, last.Referrer, last.Channel);
    }

    /// <summary>A cleaned touch, or null when nothing usable is left (a direct visit).</summary>
    public static Touch? Clean(TouchInput? input, string shopHost)
    {
        if (input is null) return null;
        var source = Text(input.Source)?.ToLowerInvariant();
        var medium = Text(input.Medium)?.ToLowerInvariant();
        var campaign = Text(input.Campaign);
        var referrer = Host(input.Referrer);
        if (referrer is not null && referrer == Host(shopHost)) referrer = null;
        if (source is null && medium is null && campaign is null && referrer is null) return null;
        return new Touch(source, medium, campaign, referrer, Classify(source, medium, campaign, referrer));
    }

    /// <summary>The channel: a known utm medium, else a source or referrer that is a search engine or social network.</summary>
    public static TrafficChannel Classify(string? source, string? medium, string? campaign, string? referrer)
    {
        if (medium is not null)
        {
            if (PaidMedia.Contains(medium)) return TrafficChannel.Paid;
            if (EmailMedia.Contains(medium)) return TrafficChannel.Email;
            if (SocialMedia.Contains(medium)) return TrafficChannel.Social;
            if (medium == "organic") return TrafficChannel.Organic;
            if (medium == "referral") return TrafficChannel.Referral;
        }
        if (source is not null || medium is not null || campaign is not null)
            return source is not null && medium is null && IsSocial(source) ? TrafficChannel.Social : TrafficChannel.Campaign;
        if (referrer is null) return TrafficChannel.Direct;
        if (Labels(referrer).Any(SearchSites.Contains) || referrer == "search.brave.com") return TrafficChannel.Organic;
        return IsSocial(referrer) ? TrafficChannel.Social : TrafficChannel.Referral;
    }

    private static bool IsSocial(string host) => SocialHosts.Contains(host) || Labels(host).Any(SocialSites.Contains);

    private static string[] Labels(string host) => host.Split('.');

    /// <summary>Trimmed, without control characters, at most <see cref="MaxLength"/>; null when empty.</summary>
    private static string? Text(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var clean = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > MaxLength) clean = clean[..MaxLength].TrimEnd();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>A host (from a host or an address), lower case without "www."; null when it is neither.</summary>
    private static string? Host(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        var host = PageViewService.ReferrerHost(text.Contains("://", StringComparison.Ordinal) ? text : $"https://{text}/");
        return host is not null && host.Contains('.', StringComparison.Ordinal) ? host : null;
    }
}
