using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Feeds;

/// <summary>
/// Emalls' product web service, in the format of its official WooCommerce plugin (Emalls Extraction API 1.4.0, which is
/// what Emalls reads; Emalls publishes no other spec): Emalls POSTs <c>token</c>, <c>page</c> and <c>limit</c> (at most
/// 100) and gets <c>count</c>, <c>max_pages</c> and <c>products</c>, newest first, prices in toman.
/// The plugin checks the token with Emalls' server; this shop does not call out for it (no runtime dependency on an
/// outside service, and the answer holds only what the shop's pages show anyway), it only requires one.
/// </summary>
public sealed class EmallsFeed(IFeedCatalog catalog, FeedMarkets markets, IOptions<StoreOptions> store) : IProductFeed
{
    public const int MaxLimit = 100;

    /// <summary>The plugin version whose answer this one follows.</summary>
    public const string FormatVersion = "1.4.0";

    public string Key => FeedKeys.Emalls;

    public string Name => "Emalls";

    public FeedMarket Market => FeedMarket.Iran;

    public FeedKind Kind => FeedKind.Api;

    /// <summary>Answers Emalls' page request like its WordPress plugin; a token must be present but is not checked with Emalls.</summary>
    public async Task<FeedResult> RespondAsync(FeedRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var token = request.Parameter("token")?.Trim();
        if (string.IsNullOrEmpty(token))
            return FeedResult.Json(new Dictionary<string, string> { ["Error"] = "Invalid token" }, 401);
        if (await markets.IranAsync(cancellationToken) is not { } market)
            return FeedResult.NotFound;

        // Like the plugin: limit at most 100 (none = 100), page from 1.
        var limit = Number(request.Parameter("limit")) is var l and > 0 ? Math.Min(l, MaxLimit) : MaxLimit;
        var page = Math.Max(1, Number(request.Parameter("page")));
        var items = (await catalog.ItemsAsync(market.Locale, market.Currency, cancellationToken)).OrderByDescending(i => i.Number).ToList();
        return FeedResult.Json(new EmallsPage(
            items.Count,
            Math.Max(1, (items.Count + limit - 1) / limit),
            items.Skip((page - 1) * limit).Take(limit).Select(Product).ToList(),
            FormatVersion,
            false,
            token,
            new EmallsMetadata("OnlineShop", ShopDomain(store.Value.PublicUrl))));
    }

    /// <summary>The shop's host without "www.", as the plugin reports it.</summary>
    internal static string ShopDomain(string publicUrl)
    {
        var host = new Uri(publicUrl).Host;
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }

    private static int Number(string? value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static EmallsProduct Product(FeedItem item) => new(
        item.Title,
        item.VariantLabel ?? "",
        item.GroupId is null ? 0 : item.Number,
        item.Id,
        Toman(item.Price),
        Toman(item.OldPrice ?? item.Price),
        item.InStock ? "instock" : "outofstock",
        item.Images,
        item.Images.Count > 0 ? item.Images[0] : null,
        item.SubCategory,
        item.Link,
        item.Description ?? "",
        // The plugin sends the specs as a list holding one object, or an empty list.
        item.Specs.Count == 0
            ? []
            : [item.Specs.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => string.Join("، ", g.Select(s => s.Value)), StringComparer.Ordinal)],
        Date(item.AddedUtc),
        Date(item.UpdatedUtc),
        item.GroupId is null ? "simple" : "variation",
        "",
        "");

    private static long Toman(decimal amount) => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static string Date(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private sealed record EmallsPage(
        [property: JsonPropertyName("count")] int Count,
        [property: JsonPropertyName("max_pages")] int MaxPages,
        [property: JsonPropertyName("products")] IReadOnlyList<EmallsProduct> Products,
        [property: JsonPropertyName("Version")] string Version,
        [property: JsonPropertyName("NeedSession")] bool NeedSession,
        [property: JsonPropertyName("TokenSendByEmalls")] string Token,
        [property: JsonPropertyName("metadata")] EmallsMetadata Metadata);

    private sealed record EmallsMetadata(
        [property: JsonPropertyName("platform")] string Platform,
        [property: JsonPropertyName("shop_domain")] string? ShopDomain);

    private sealed record EmallsProduct(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("subtitle")] string Subtitle,
        [property: JsonPropertyName("parent_id")] long ParentId,
        [property: JsonPropertyName("page_unique")] string PageUnique,
        [property: JsonPropertyName("current_price")] long CurrentPrice,
        [property: JsonPropertyName("old_price")] long OldPrice,
        [property: JsonPropertyName("availability")] string Availability,
        [property: JsonPropertyName("image_links")] IReadOnlyList<string> ImageLinks,
        [property: JsonPropertyName("image_link")] string? ImageLink,
        [property: JsonPropertyName("category_name")] string CategoryName,
        [property: JsonPropertyName("page_url")] string PageUrl,
        [property: JsonPropertyName("short_desc")] string ShortDesc,
        [property: JsonPropertyName("spec")] IReadOnlyList<Dictionary<string, string>> Spec,
        [property: JsonPropertyName("date_added")] string DateAdded,
        [property: JsonPropertyName("date_updated")] string DateUpdated,
        [property: JsonPropertyName("product_type")] string ProductType,
        [property: JsonPropertyName("registry")] string Registry,
        [property: JsonPropertyName("guarantee")] string Guarantee);
}
