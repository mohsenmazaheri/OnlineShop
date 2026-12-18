using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Pricing;
using OnlineShop.Domain.Catalog;

namespace OnlineShop.Application.Feeds;

/// <summary>A variant's choice on one axis ("color" → "Colour" → "Blue"), in the feed's language.</summary>
public sealed record FeedOption(string Code, string Name, string Value);

/// <summary>One specification line in the feed's language ("Screen" → "6.5 inch").</summary>
public sealed record FeedSpec(string Name, string Value);

/// <summary>
/// One buyable thing in a feed: a product without variants, or one variant. Prices are already in the feed's
/// currency, converted exactly as the storefront shows them; <see cref="OldPrice"/> is set only when it is higher.
/// </summary>
public sealed record FeedItem(
    string Id,
    string? GroupId,
    long Number,
    string Title,
    string? VariantLabel,
    string? Description,
    string Link,
    IReadOnlyList<string> Images,
    decimal Price,
    decimal? OldPrice,
    DateTime? SaleEndsUtc,
    bool InStock,
    string? Brand,
    string? Gtin,
    string? Mpn,
    int? WeightGrams,
    string Category,
    string SubCategory,
    IReadOnlyList<FeedOption> Options,
    IReadOnlyList<FeedSpec> Specs,
    DateTime AddedUtc,
    DateTime UpdatedUtc);

/// <summary>The shop's published products as feed items, in one language and currency.</summary>
public interface IFeedCatalog
{
    /// <summary>
    /// Newest product first (variants in their order). Only products written in <paramref name="locale"/> (the
    /// default language always): a feed in one language must not list texts in another.
    /// </summary>
    Task<IReadOnlyList<FeedItem>> ItemsAsync(string locale, PublicCurrency currency, CancellationToken cancellationToken = default);
}

/// <summary>
/// Remembers built item lists for a few minutes: services fetch a feed page by page (Torob reads 100 items a call), so
/// every page would otherwise read the whole catalogue again. Prices are at most <see cref="Lifetime"/> old.
/// </summary>
public sealed class FeedItemCache(TimeProvider clock)
{
    /// <summary>How long a built list is reused.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, IReadOnlyList<FeedItem> Items)> _entries = new(StringComparer.Ordinal);

    /// <summary>The cached list for <paramref name="key"/>, built anew when missing or too old.</summary>
    public async Task<IReadOnlyList<FeedItem>> GetAsync(string key, Func<Task<IReadOnlyList<FeedItem>>> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var now = clock.GetUtcNow();
        if (_entries.TryGetValue(key, out var entry) && entry.Until > now)
            return entry.Items;
        var items = await build();
        _entries[key] = (now + Lifetime, items);
        return items;
    }

    /// <summary>Forgets everything (tests, or after the catalogue changed a lot).</summary>
    public void Clear() => _entries.Clear();
}

/// <summary>Reads the feed items from the database (see <see cref="IFeedCatalog"/>), cached per language and currency.</summary>
public sealed class FeedCatalog(IApplicationDbContext db, IOptions<StoreOptions> store, FeedItemCache cache) : IFeedCatalog
{
    /// <summary>
    /// The newest this many products (with their variants). A list this long is a few tens of MB in memory per language
    /// and currency while it is cached; measured with 20,000 products in phase 11b.
    /// </summary>
    public const int MaxProducts = 50_000;

    public const int MaxImages = 11;

    public Task<IReadOnlyList<FeedItem>> ItemsAsync(string locale, PublicCurrency currency, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currency);
        var key = string.Create(CultureInfo.InvariantCulture, $"{locale}|{currency.Code}|{currency.Rate}|{currency.RoundingStep}|{currency.Decimals}");
        return cache.GetAsync(key, () => BuildAsync(locale, currency, cancellationToken));
    }

    private async Task<IReadOnlyList<FeedItem>> BuildAsync(string locale, PublicCurrency currency, CancellationToken cancellationToken)
    {
        var isDefault = locale == store.Value.DefaultLocale;
        var products = await db.Products.AsNoTracking()
            .Where(p => p.IsPublished && (isDefault || p.Translations.Any(t => t.Locale == locale)))
            .OrderByDescending(p => p.PublicNumber)
            .Take(MaxProducts)
            .Select(p => new ProductRow(
                p.Id,
                p.PublicNumber,
                p.SKU,
                p.Translations.Where(t => t.Locale == locale && t.Name != "").Select(t => t.Name).FirstOrDefault() ?? p.Name,
                p.Translations.Where(t => t.Locale == locale && t.Slug != null && t.Slug != "").Select(t => t.Slug).FirstOrDefault() ?? p.Slug,
                p.Translations.Where(t => t.Locale == locale).Select(t => t.Description).FirstOrDefault() ?? p.Description,
                p.Price,
                p.CompareAtPrice,
                p.SaleEndsUtc,
                p.Stock - p.Reserved,
                p.Brand == null ? null : p.Brand.Translations.Where(t => t.Locale == locale).Select(t => t.Name).FirstOrDefault() ?? p.Brand.Name,
                p.ProductGroup.SubCategory.Category.Translations.Where(t => t.Locale == locale).Select(t => t.Name).FirstOrDefault()
                    ?? p.ProductGroup.SubCategory.Category.Name,
                p.ProductGroup.SubCategory.Translations.Where(t => t.Locale == locale).Select(t => t.Name).FirstOrDefault()
                    ?? p.ProductGroup.SubCategory.Name,
                p.Gtin,
                p.Mpn,
                p.WeightGrams,
                p.CreatedUtc,
                p.ModifiedUtc ?? p.CreatedUtc))
            .ToListAsync(cancellationToken);
        if (products.Count == 0)
            return [];

        // Flat follow-up queries (no cartesian products, and SQLite has no APPLY for per-row translated collections).
        var ids = products.Select(p => p.Id).ToList();
        var images = (await db.ProductImages.AsNoTracking()
            .Where(i => ids.Contains(i.ProductId))
            .OrderBy(i => i.SortOrder)
            .Select(i => new { i.ProductId, i.Url })
            .ToListAsync(cancellationToken)).ToLookup(i => i.ProductId, i => Absolute(i.Url));

        // The values flat; the specs' names and the options' labels (a few hundred at most) translated once.
        var specValues = await db.ProductSpecValues.AsNoTracking()
            .Where(v => ids.Contains(v.ProductId))
            .Select(v => new { v.ProductId, v.SpecId, v.OptionId, v.NumberValue, v.TextValue })
            .ToListAsync(cancellationToken);
        var specNames = await db.ProductSpecs.AsNoTracking()
            .Where(s => s.Kind != SpecKind.Boolean)
            .Select(s => new
            {
                s.Id,
                s.SortOrder,
                Name = s.Translations.Where(t => t.Locale == locale).Select(t => t.Name).FirstOrDefault() ?? s.Name,
                Unit = s.Translations.Where(t => t.Locale == locale).Select(t => t.Unit).FirstOrDefault() ?? s.Unit,
            })
            .ToDictionaryAsync(s => s.Id, cancellationToken);
        var labels = await OptionLabelsAsync(specValues.Where(v => v.OptionId is not null).Select(v => v.OptionId!.Value).Distinct().ToList(), locale, cancellationToken);
        var specs = specValues
            .Where(v => specNames.ContainsKey(v.SpecId))
            .OrderBy(v => specNames[v.SpecId].SortOrder)
            .Select(v =>
            {
                var spec = specNames[v.SpecId];
                var text = v.OptionId is { } option ? labels.GetValueOrDefault(option) : v.TextValue;
                return (v.ProductId, Spec: new FeedSpec(spec.Name, SpecValue(v.NumberValue, spec.Unit, text)));
            })
            .Where(v => v.Spec.Value.Length > 0)
            .ToLookup(v => v.ProductId, v => v.Spec);

        var variants = (await db.ProductVariants.AsNoTracking()
            .Where(v => ids.Contains(v.ProductId))
            .OrderBy(v => v.SortOrder)
            .Select(v => new VariantRow(v.ProductId, v.Sku, v.Gtin, v.Price, v.CompareAtPrice, v.Stock - v.Reserved,
                v.Options.Select(o => new OptionRef(o.SpecId, o.OptionId)).ToList()))
            .ToListAsync(cancellationToken)).ToLookup(v => v.ProductId);
        var (axes, values) = await OptionNamesAsync(variants.SelectMany(g => g).SelectMany(v => v.Options).ToList(), locale, cancellationToken);

        var items = new List<FeedItem>();
        foreach (var p in products)
        {
            var link = $"{store.Value.PublicUrl.TrimEnd('/')}/{locale}/p/{p.Number}/{Uri.EscapeDataString(p.Slug)}";
            var pictures = images[p.Id].Take(MaxImages).ToList();
            var lines = specs[p.Id].ToList();
            if (!variants[p.Id].Any())
            {
                items.Add(Item(p, IdOf(p.Sku, p.Number), null, null, link, pictures, p.Price, p.CompareAtPrice, p.Available, p.Gtin, [], lines, currency));
                continue;
            }
            foreach (var v in variants[p.Id])
            {
                var options = v.Options
                    .Where(o => axes.ContainsKey(o.SpecId) && values.ContainsKey(o.OptionId))
                    .OrderBy(o => axes[o.SpecId].Order)
                    .Select(o => new FeedOption(axes[o.SpecId].Code, axes[o.SpecId].Name, values[o.OptionId]))
                    .ToList();
                var label = options.Count == 0 ? v.Sku : string.Join(", ", options.Select(o => o.Value));
                items.Add(Item(
                    p, v.Sku, IdOf(p.Sku, p.Number), label, $"{link}?sku={Uri.EscapeDataString(v.Sku)}", pictures,
                    v.Price ?? p.Price, v.Price is null ? p.CompareAtPrice : v.CompareAtPrice, v.Available, v.Gtin ?? p.Gtin, options,
                    [.. lines, .. options.Select(o => new FeedSpec(o.Name, o.Value))], currency));
            }
        }
        return items;
    }

    private static FeedItem Item(
        ProductRow p, string id, string? groupId, string? label, string link, IReadOnlyList<string> images, decimal price, decimal? compareAt,
        int available, string? gtin, IReadOnlyList<FeedOption> options, IReadOnlyList<FeedSpec> specs, PublicCurrency currency)
    {
        var shown = CurrencyConversion.Convert(price, currency);
        decimal? old = compareAt is { } c && c > price ? CurrencyConversion.Convert(c, currency) : null;
        if (old <= shown)
            old = null;
        return new FeedItem(
            id, groupId, p.Number, p.Name, label, string.IsNullOrWhiteSpace(p.Description) ? null : p.Description.Trim(), link, images,
            shown, old, old is null ? null : p.SaleEndsUtc, available > 0, p.Brand, gtin, p.Mpn, p.WeightGrams, p.Category, p.SubCategory,
            options, specs, p.AddedUtc, p.UpdatedUtc);
    }

    /// <summary>The product's SKU, or its public number when it has none (ids must never be empty).</summary>
    internal static string IdOf(string sku, long number) =>
        string.IsNullOrWhiteSpace(sku) ? number.ToString(CultureInfo.InvariantCulture) : sku;

    internal static string SpecValue(decimal? number, string? unit, string? text)
    {
        if (number is { } n)
        {
            var value = n.ToString("0.##########", CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(unit) ? value : $"{value} {unit.Trim()}";
        }
        return text?.Trim() ?? "";
    }

    private string Absolute(string url) =>
        url.StartsWith('/') ? store.Value.PublicUrl.TrimEnd('/') + url : url;

    private async Task<(Dictionary<Guid, (string Code, string Name, int Order)> Axes, Dictionary<Guid, string> Values)> OptionNamesAsync(
        List<OptionRef> used, string locale, CancellationToken cancellationToken)
    {
        if (used.Count == 0)
            return ([], []);
        var specIds = used.Select(o => o.SpecId).Distinct().ToList();
        var optionIds = used.Select(o => o.OptionId).Distinct().ToList();
        var specs = await db.ProductSpecs.AsNoTracking()
            .Where(s => specIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Code, s.SortOrder, Name = s.Translations.Where(t => t.Locale == locale).Select(t => t.Name).FirstOrDefault() ?? s.Name })
            .ToListAsync(cancellationToken);
        return (specs.ToDictionary(s => s.Id, s => (s.Code, s.Name, s.SortOrder)), await OptionLabelsAsync(optionIds, locale, cancellationToken));
    }

    /// <summary>The options' labels in the language (a deleted option has none).</summary>
    private async Task<Dictionary<Guid, string>> OptionLabelsAsync(List<Guid> ids, string locale, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : await db.SpecOptions.AsNoTracking()
                .Where(o => ids.Contains(o.Id))
                .Select(o => new { o.Id, Value = o.Translations.Where(t => t.Locale == locale).Select(t => t.Value).FirstOrDefault() ?? o.Value })
                .ToDictionaryAsync(o => o.Id, o => o.Value, cancellationToken);

    private sealed record ProductRow(
        Guid Id, long Number, string Sku, string Name, string Slug, string? Description, decimal Price, decimal? CompareAtPrice, DateTime? SaleEndsUtc,
        int Available, string? Brand, string Category, string SubCategory, string? Gtin, string? Mpn, int? WeightGrams, DateTime AddedUtc, DateTime UpdatedUtc);

    private sealed record OptionRef(Guid SpecId, Guid OptionId);

    private sealed record VariantRow(Guid ProductId, string Sku, string? Gtin, decimal? Price, decimal? CompareAtPrice, int Available, List<OptionRef> Options);
}
