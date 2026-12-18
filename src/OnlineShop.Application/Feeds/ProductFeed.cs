using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Pricing;

namespace OnlineShop.Application.Feeds;

/// <summary>The feeds' keys: in their addresses and in the admin's list of feeds turned off.</summary>
public static class FeedKeys
{
    public const string Google = "google";
    public const string Meta = "meta";
    public const string Torob = "torob";
    public const string Emalls = "emalls";
}

/// <summary>Which prices and texts a feed carries.</summary>
public enum FeedMarket
{
    /// <summary>One file per language and currency the shop offers (Google, Meta).</summary>
    Any,

    /// <summary>Iranian price comparison: Persian texts (else the default language) and prices in toman.</summary>
    Iran,
}

/// <summary>How a service reads the feed.</summary>
public enum FeedKind
{
    /// <summary>The service downloads a file: <c>GET /api/v1/feeds/{key}/{locale}/{currency}.xml</c>.</summary>
    File,

    /// <summary>The service calls the shop page by page: <c>POST /api/v1/feeds/{key}</c>.</summary>
    Api,
}

/// <summary>
/// One call to a feed, as the endpoint received it. <see cref="Parameters"/> merges the query string, a form body and
/// the top-level values of a JSON body (services differ in how they send the same names); <see cref="Body"/> is the
/// raw body for feeds that read a JSON document.
/// </summary>
public sealed record FeedRequest(
    string? Locale,
    string? Currency,
    IReadOnlyDictionary<string, string> Parameters,
    string? Body,
    IReadOnlyDictionary<string, string> Headers)
{
    public static FeedRequest File(string locale, string currency) =>
        new(locale, currency, new Dictionary<string, string>(), null, new Dictionary<string, string>());

    public string? Parameter(string name) => Parameters.TryGetValue(name, out var value) ? value : null;

    public string? Header(string name) =>
        Headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}

/// <summary>What the endpoint sends back, as is.</summary>
public sealed record FeedResult(int Status, string ContentType, string Body)
{
    public const string JsonType = "application/json; charset=utf-8";
    public const string XmlType = "application/xml; charset=utf-8";

    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static FeedResult NotFound { get; } = new(404, "text/plain; charset=utf-8", "Not found");

    public static FeedResult Xml(string body) => new(200, XmlType, body);

    public static FeedResult Json<T>(T value, int status = 200) => new(status, JsonType, JsonSerializer.Serialize(value, JsonOptions));
}

/// <summary>
/// A product feed for one service (docs/SEO-MARKETING.md §10). Adding a service = one more implementation registered
/// as <see cref="IProductFeed"/>; it reads the items from <see cref="IFeedCatalog"/> and writes the service's format.
/// </summary>
public interface IProductFeed
{
    /// <summary>Stable key in addresses and settings (<see cref="FeedKeys"/>).</summary>
    string Key { get; }

    /// <summary>The service's name as people know it.</summary>
    string Name { get; }

    FeedMarket Market { get; }

    FeedKind Kind { get; }

    /// <summary>Answers a call; the feed checks its own parameters and credentials.</summary>
    Task<FeedResult> RespondAsync(FeedRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Where a feed's language and currency come from.</summary>
public sealed class FeedMarkets(CurrencyService currencies, IOptions<StoreOptions> store)
{
    public const string IranLocale = "fa";

    /// <summary>The language and currency of a file feed: one the shop offers, else null (404).</summary>
    public async Task<(string Locale, PublicCurrency Currency)?> FileAsync(string? locale, string? currency, CancellationToken cancellationToken = default)
    {
        if (locale is null || !store.Value.LocaleList.Contains(locale, StringComparer.Ordinal) || currency is null)
            return null;
        var settings = await currencies.GetPublicAsync(cancellationToken);
        var offered = settings.Currencies.FirstOrDefault(c => string.Equals(c.Code, currency, StringComparison.OrdinalIgnoreCase));
        return offered is null ? null : (locale, offered);
    }

    /// <summary>Persian (else the default language) and toman, or null when the shop has no Iranian prices.</summary>
    public async Task<(string Locale, PublicCurrency Currency)?> IranAsync(CancellationToken cancellationToken = default)
    {
        var toman = Toman(await currencies.GetPublicAsync(cancellationToken));
        if (toman is null)
            return null;
        var locale = store.Value.LocaleList.Contains(IranLocale, StringComparer.Ordinal) ? IranLocale : store.Value.DefaultLocale;
        return (locale, toman);
    }

    /// <summary>
    /// Prices in whole toman: the shop's toman currency (IRT) when it offers one, so the price is the one the site
    /// shows, else rials ÷ 10 (base or offered IRR). Null when the shop has neither.
    /// </summary>
    public static PublicCurrency? Toman(CurrencySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Currencies.FirstOrDefault(c => c.Code == "IRT") is { } irt)
            return irt with { Decimals = 0, RoundingStep = Math.Max(1, irt.RoundingStep) };
        if (settings.Currencies.FirstOrDefault(c => c.Code == "IRR") is { } irr)
            return new PublicCurrency("IRT", null, 0, 1, irr.Rate / 10);
        return null;
    }
}

/// <summary>Answers a call to a feed that exists and is on; the endpoints stay thin.</summary>
public sealed class ProductFeedService(IEnumerable<IProductFeed> feeds, Settings.IStoreSettings settings)
{
    public IReadOnlyList<IProductFeed> All { get; } = [.. feeds];

    /// <summary>The feed with this key; null for an unknown one.</summary>
    public IProductFeed? Find(string key) => All.FirstOrDefault(f => f.Key == key);

    /// <summary>Lets the feed answer; 404 when it is unknown, of the other kind (file or API) or turned off.</summary>
    public async Task<FeedResult> RespondAsync(string key, FeedKind kind, FeedRequest request, CancellationToken cancellationToken = default)
    {
        var feed = Find(key);
        if (feed is null || feed.Kind != kind || !settings.FeedOn(feed.Key))
            return FeedResult.NotFound;
        return await feed.RespondAsync(request, cancellationToken);
    }
}
