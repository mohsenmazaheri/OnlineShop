using System.Globalization;
using System.Text;
using System.Xml;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Pricing;

namespace OnlineShop.Application.Feeds;

/// <summary>Where Google and Meta differ in the same RSS 2.0 format.</summary>
/// <param name="BrandRequired">The catalogue refuses items without a brand, GTIN or MPN and has no identifier_exists: the
/// shop's name is then the brand (Meta).</param>
public sealed record ShoppingDialect(string InStock, string OutOfStock, bool IdentifierExists, bool DescriptionRequired, bool BrandRequired)
{
    /// <summary>Google Merchant Center product data specification.</summary>
    public static ShoppingDialect Google { get; } = new("in_stock", "out_of_stock", IdentifierExists: true, DescriptionRequired: false, BrandRequired: false);

    /// <summary>
    /// Meta (Facebook/Instagram) catalogue: same tags, availability with a space, a description always, a brand (or GTIN/MPN)
    /// always.
    /// </summary>
    public static ShoppingDialect Meta { get; } = new("in stock", "out of stock", IdentifierExists: false, DescriptionRequired: true, BrandRequired: true);
}

/// <summary>
/// Writes items as an RSS 2.0 shopping feed with the <c>g:</c> namespace, which Google Merchant Center and Meta both
/// read: one &lt;item&gt; per product or variant (variants share <c>item_group_id</c> and carry their colour/size).
/// Prices are the ones the page shows; an offer has the old price as price and the offer as sale price.
/// </summary>
public static class ShoppingFeedXml
{
    public const string Namespace = "http://base.google.com/ns/1.0";
    public const int TitleMaxLength = 150;
    public const int DescriptionMaxLength = 5000;

    /// <summary>Variant axes with a tag of their own; others stay in the title.</summary>
    private static readonly Dictionary<string, string> AxisTags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["color"] = "color", ["colour"] = "color", ["size"] = "size", ["material"] = "material", ["pattern"] = "pattern",
    };

    public static string Write(
        IReadOnlyList<FeedItem> items, PublicCurrency currency, ShoppingDialect dialect, string shopName, string homeUrl, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(dialect);
        var output = new StringBuilder();
        var settings = new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true };
        output.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
        using (var xml = XmlWriter.Create(output, settings))
        {
            xml.WriteStartElement("rss");
            xml.WriteAttributeString("version", "2.0");
            xml.WriteAttributeString("xmlns", "g", null, Namespace);
            xml.WriteStartElement("channel");
            xml.WriteElementString("title", shopName);
            xml.WriteElementString("link", homeUrl);
            xml.WriteElementString("description", shopName);
            foreach (var item in items)
                WriteItem(xml, item, currency, dialect, shopName, nowUtc);
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
        return output.ToString();
    }

    private static void WriteItem(XmlWriter xml, FeedItem item, PublicCurrency currency, ShoppingDialect dialect, string shopName, DateTime nowUtc)
    {
        void G(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                xml.WriteElementString("g", name, Namespace, Clean(value));
        }

        var title = item.VariantLabel is null ? item.Title : $"{item.Title} – {item.VariantLabel}";
        xml.WriteStartElement("item");
        G("id", item.Id);
        G("title", Cut(title, TitleMaxLength));
        G("description", Cut(item.Description ?? (dialect.DescriptionRequired ? title : null), DescriptionMaxLength));
        G("link", item.Link);
        if (item.Images.Count > 0)
            G("image_link", item.Images[0]);
        foreach (var image in item.Images.Skip(1).Take(10))
            G("additional_image_link", image);
        G("availability", item.InStock ? dialect.InStock : dialect.OutOfStock);
        if (item.OldPrice is { } old)
        {
            G("price", Money(old, currency));
            G("sale_price", Money(item.Price, currency));
            if (item.SaleEndsUtc is { } ends && ends > nowUtc)
                G("sale_price_effective_date", $"{Iso(nowUtc)}/{Iso(ends)}");
        }
        else
        {
            G("price", Money(item.Price, currency));
        }
        G("condition", "new");
        G("brand", item.Brand ?? (dialect.BrandRequired && item.Gtin is null && item.Mpn is null ? shopName : null));
        G("gtin", item.Gtin);
        G("mpn", item.Mpn);
        // Google asks for "no" when a product has no barcode and no brand + part number (made by the shop, say).
        if (dialect.IdentifierExists && item.Gtin is null && (item.Mpn is null || item.Brand is null))
            G("identifier_exists", "no");
        G("item_group_id", item.GroupId);
        foreach (var option in item.Options)
            if (AxisTags.TryGetValue(option.Code, out var tag))
                G(tag, option.Value);
        G("product_type", $"{item.Category} > {item.SubCategory}");
        if (item.WeightGrams is { } grams and > 0)
            G("shipping_weight", string.Create(CultureInfo.InvariantCulture, $"{grams} g"));
        xml.WriteEndElement();
    }

    /// <summary>"1234.50 EUR": the currency's decimals, a point, the code (Google and Meta read only this form).</summary>
    public static string Money(decimal amount, PublicCurrency currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        var decimals = Math.Clamp(currency.Decimals, 0, 4);
        // IRT is the storefront's name for toman, which has no ISO code: the services get rials (IRR).
        if (currency.Code == "IRT")
            return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(amount * 10, 0, MidpointRounding.AwayFromZero):0} IRR");
        return string.Create(CultureInfo.InvariantCulture, $"{amount.ToString("F" + decimals, CultureInfo.InvariantCulture)} {currency.Code}");
    }

    private static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";

    /// <summary>Drops characters XML 1.0 cannot carry (control characters pasted with a text).</summary>
    internal static string Clean(string value) =>
        value.Any(c => !XmlConvert.IsXmlChar(c)) ? new string(value.Where(XmlConvert.IsXmlChar).ToArray()) : value;
}

/// <summary>A downloadable shopping feed (Google, Meta) in one of the shop's languages and currencies.</summary>
public abstract class ShoppingFeed(IFeedCatalog catalog, FeedMarkets markets, Settings.IStoreSettings settings, IOptions<StoreOptions> store, TimeProvider clock)
    : IProductFeed
{
    public abstract string Key { get; }

    public abstract string Name { get; }

    protected abstract ShoppingDialect Dialect { get; }

    public FeedMarket Market => FeedMarket.Any;

    public FeedKind Kind => FeedKind.File;

    /// <summary>The XML file for the address's language and currency; 404 for a pair the shop does not offer.</summary>
    public async Task<FeedResult> RespondAsync(FeedRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await markets.FileAsync(request.Locale, request.Currency, cancellationToken) is not { } market)
            return FeedResult.NotFound;
        var items = await catalog.ItemsAsync(market.Locale, market.Currency, cancellationToken);
        var home = $"{store.Value.PublicUrl.TrimEnd('/')}/{market.Locale}";
        return FeedResult.Xml(ShoppingFeedXml.Write(items, market.Currency, Dialect, settings.Name, home, clock.GetUtcNow().UtcDateTime));
    }
}

/// <summary>The Google Merchant Center product feed (RSS 2.0 with the <c>g:</c> namespace).</summary>
public sealed class GoogleShoppingFeed(IFeedCatalog catalog, FeedMarkets markets, Settings.IStoreSettings settings, IOptions<StoreOptions> store, TimeProvider clock)
    : ShoppingFeed(catalog, markets, settings, store, clock)
{
    public override string Key => FeedKeys.Google;

    public override string Name => "Google Merchant Center";

    protected override ShoppingDialect Dialect => ShoppingDialect.Google;
}

/// <summary>The Meta (Facebook, Instagram) catalog feed: Google's format; an item without brand, GTIN or MPN gets the shop's name as brand.</summary>
public sealed class MetaCatalogFeed(IFeedCatalog catalog, FeedMarkets markets, Settings.IStoreSettings settings, IOptions<StoreOptions> store, TimeProvider clock)
    : ShoppingFeed(catalog, markets, settings, store, clock)
{
    public override string Key => FeedKeys.Meta;

    public override string Name => "Meta Catalog";

    protected override ShoppingDialect Dialect => ShoppingDialect.Meta;
}
