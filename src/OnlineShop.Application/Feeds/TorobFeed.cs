using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Feeds;

/// <summary>Checks the token Torob signs every call with (EdDSA JWT; Infrastructure holds Torob's public key).</summary>
public interface ITorobTokens
{
    /// <summary>
    /// True when <paramref name="token"/> is signed by Torob, is valid now (exp, nbf) and was made for
    /// <paramref name="audience"/> (the shop's host, with its port when it has one).
    /// </summary>
    bool IsValid(string? token, string? version, string audience);
}

/// <summary>
/// Torob's Product API v3 (github.com/torob/Torob-Sync, product_api_v3.md): Torob POSTs one of
/// <c>{"page_urls": […]}</c>, <c>{"page_uniques": […]}</c>, <c>{"page": n, "sort": …}</c> or
/// <c>{"sort": "product_id_desc", "cursor": …}</c> with an <c>X-Torob-Token</c>; the shop answers 100 items a page.
/// Prices are whole toman, 0 when out of stock; variants share <c>product_group_id</c>.
/// </summary>
public sealed class TorobFeed(IFeedCatalog catalog, FeedMarkets markets, ITorobTokens tokens, IOptions<StoreOptions> store) : IProductFeed
{
    public const int PageSize = 100;
    public const string ApiVersion = "torob_api_v3";
    public const string TokenHeader = "X-Torob-Token";
    public const string TokenVersionHeader = "X-Torob-Token-Version";

    private static readonly string[] Sorts = ["date_added_desc", "date_updated_desc", "product_id_desc"];

    public string Key => FeedKeys.Torob;

    public string Name => "Torob";

    public FeedMarket Market => FeedMarket.Iran;

    public FeedKind Kind => FeedKind.Api;

    /// <summary>Answers Torob's API v3 request; only with a valid signed token for this shop's host (401 otherwise).</summary>
    public async Task<FeedResult> RespondAsync(FeedRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var audience = new Uri(store.Value.PublicUrl).Authority;
        if (!tokens.IsValid(request.Header(TokenHeader), request.Header(TokenVersionHeader), audience))
            return Error("invalid or missing token", 401);
        if (Parse(request.Body) is not { } query)
            return Error("the body must have page_urls, page_uniques, page and sort, or sort and cursor", 400);
        if (query.Error is not null)
            return Error(query.Error, 400);
        if (await markets.IranAsync(cancellationToken) is not { } market)
            return FeedResult.NotFound;

        var items = await catalog.ItemsAsync(market.Locale, market.Currency, cancellationToken);
        if (query.Urls is { } urls)
            return Page(Matching(items, urls), page: 1, single: true);
        if (query.Uniques is { } uniques)
        {
            var wanted = uniques.ToHashSet(StringComparer.Ordinal);
            return Page(items.Where(i => wanted.Contains(i.Id)).ToList(), page: 1, single: true);
        }

        var sorted = query.Sort switch
        {
            "date_added_desc" => items.OrderByDescending(i => i.AddedUtc).ThenByDescending(i => i.Number),
            "date_updated_desc" => items.OrderByDescending(i => i.UpdatedUtc).ThenByDescending(i => i.Number),
            _ => items.OrderByDescending(i => i.Number),
        };
        return Page(sorted.ToList(), query.Page, single: false, cursor: query.Cursor);
    }

    private static FeedResult Page(List<FeedItem> items, int page, bool single, bool cursor = false)
    {
        var maxPages = Math.Max(1, (items.Count + PageSize - 1) / PageSize);
        var products = single ? items : items.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        return FeedResult.Json(new TorobPage(
            ApiVersion,
            cursor ? null : page,
            items.Count,
            maxPages,
            cursor && page < maxPages ? (page + 1).ToString(CultureInfo.InvariantCulture) : null,
            products.Select(Product).ToList()));
    }

    /// <summary>The items behind addresses Torob already knows: a product page lists all its variants, <c>?sku=</c> one.</summary>
    private List<FeedItem> Matching(IReadOnlyList<FeedItem> items, IReadOnlyList<string> urls)
    {
        var shop = new Uri(store.Value.PublicUrl);
        var found = new List<FeedItem>();
        foreach (var url in urls)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !string.Equals(uri.Host, shop.Host, StringComparison.OrdinalIgnoreCase))
                continue;
            var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts[1] != "p" || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                continue;
            var sku = System.Web.HttpUtility.ParseQueryString(uri.Query)["sku"];
            found.AddRange(items.Where(i => i.Number == number && (sku is null || i.Id == sku) && !found.Contains(i)));
        }
        return found;
    }

    private static TorobProduct Product(FeedItem item) => new(
        item.Id,
        item.Link,
        item.GroupId,
        Cut(item.Title, 500)!,
        Cut(item.VariantLabel, 500),
        item.InStock ? Toman(item.Price) : 0,
        item.InStock && item.OldPrice is { } old ? Toman(old) : null,
        item.InStock,
        Cut(item.SubCategory, 200),
        item.Images.Where(i => i.Length <= 1000).ToList(),
        Cut(item.Description, 500),
        item.Specs.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => string.Join("، ", g.Select(s => s.Value)), StringComparer.Ordinal),
        Date(item.AddedUtc),
        Date(item.UpdatedUtc));

    private static long Toman(decimal amount) => (long)Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static string Date(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..max];

    private static FeedResult Error(string message, int status) => FeedResult.Json(new { error = message }, status);

    /// <summary>
    /// Exactly one of the four forms; no defaults are assumed (the spec asks for 400 on anything else). Null when the
    /// body is not a JSON object.
    /// </summary>
    internal static TorobQuery? Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            if (root.TryGetProperty("page_urls", out var urls))
                return Strings(urls) is { Count: > 0 and <= PageSize } list ? new TorobQuery(list, null, "", 1, false, null) : Invalid("page_urls must list 1 to 100 addresses");
            if (root.TryGetProperty("page_uniques", out var uniques))
                return Strings(uniques) is { Count: > 0 and <= PageSize } list ? new TorobQuery(null, list, "", 1, false, null) : Invalid("page_uniques must list 1 to 100 ids");
            if (!root.TryGetProperty("sort", out var sortValue) || sortValue.ValueKind != JsonValueKind.String)
                return Invalid("sort parameter is not provided");
            var sort = sortValue.GetString()!;
            if (!Sorts.Contains(sort))
                return Invalid("sort must be date_added_desc, date_updated_desc or product_id_desc");
            if (root.TryGetProperty("page", out var page))
                return page.ValueKind == JsonValueKind.Number && page.TryGetInt32(out var n) && n >= 1
                    ? new TorobQuery(null, null, sort, n, false, null)
                    : Invalid("page must be a whole number from 1");
            if (sort != "product_id_desc")
                return Invalid("page parameter is not provided");
            if (!root.TryGetProperty("cursor", out var cursor) || cursor.ValueKind == JsonValueKind.Null)
                return new TorobQuery(null, null, sort, 1, true, null);
            return cursor.ValueKind == JsonValueKind.String && int.TryParse(cursor.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var next) && next >= 1
                ? new TorobQuery(null, null, sort, next, true, null)
                : Invalid("cursor is not valid");
        }
    }

    private static TorobQuery Invalid(string error) => new(null, null, "", 1, false, error);

    private static List<string>? Strings(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String)
            ? value.EnumerateArray().Select(v => v.GetString()!).ToList()
            : null;

    internal sealed record TorobQuery(IReadOnlyList<string>? Urls, IReadOnlyList<string>? Uniques, string Sort, int Page, bool Cursor, string? Error);

    private sealed record TorobPage(
        [property: JsonPropertyName("api_version")] string ApiVersion,
        [property: JsonPropertyName("current_page"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CurrentPage,
        [property: JsonPropertyName("total")] int Total,
        [property: JsonPropertyName("max_pages")] int MaxPages,
        [property: JsonPropertyName("next_cursor")] string? NextCursor,
        [property: JsonPropertyName("products")] IReadOnlyList<TorobProduct> Products);

    private sealed record TorobProduct(
        [property: JsonPropertyName("page_unique")] string PageUnique,
        [property: JsonPropertyName("page_url")] string PageUrl,
        [property: JsonPropertyName("product_group_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProductGroupId,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("subtitle"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subtitle,
        [property: JsonPropertyName("current_price")] long CurrentPrice,
        [property: JsonPropertyName("old_price"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? OldPrice,
        [property: JsonPropertyName("availability")] bool Availability,
        [property: JsonPropertyName("category_name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CategoryName,
        [property: JsonPropertyName("image_links")] IReadOnlyList<string> ImageLinks,
        [property: JsonPropertyName("short_desc"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ShortDesc,
        [property: JsonPropertyName("spec")] IReadOnlyDictionary<string, string> Spec,
        [property: JsonPropertyName("date_added")] string DateAdded,
        [property: JsonPropertyName("date_updated")] string DateUpdated);
}
