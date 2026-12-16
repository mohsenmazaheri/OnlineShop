using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Application.Common;
using OnlineShop.Application.Feeds;
using OnlineShop.Application.Pricing;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Pricing;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class FeedCatalogTests : DemoCatalogTestBase
{
    private static readonly PublicCurrency Eur = new("EUR", "€", 2, 0.01m, 1);

    private FeedCatalog Catalog(AppDbContext db, FeedItemCache? cache = null) =>
        new(db, Options.Create(Store), cache ?? new FeedItemCache(Database.Clock));

    [Fact]
    public async Task Every_variant_is_an_item_of_its_group_with_its_choices_offer_and_stock()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var items = await Catalog(db).ItemsAsync("en", Eur);

        Assert.Equal(await db.Products.CountAsync(p => p.IsPublished && !p.Variants.Any()) + await db.ProductVariants.CountAsync(), items.Count);
        var hoodie = items.Where(i => i.GroupId == "DEMO-FSH-003").ToList();
        Assert.Equal(8, hoodie.Count);
        var grayXl = hoodie.Single(i => i.Id == "DEMO-FSH-003-GR-XL");
        Assert.False(grayXl.InStock);
        Assert.Equal("Ranna Unisex Cotton Hoodie", grayXl.Title);
        Assert.Equal(["color", "size"], grayXl.Options.Select(o => o.Code));
        Assert.Equal(string.Join(", ", grayXl.Options.Select(o => o.Value)), grayXl.VariantLabel);
        Assert.EndsWith("?sku=DEMO-FSH-003-GR-XL", grayXl.Link, StringComparison.Ordinal);
        Assert.StartsWith($"http://localhost:3000/en/p/{grayXl.Number}/", grayXl.Link, StringComparison.Ordinal);
        Assert.Equal(39m, grayXl.Price);
        Assert.Equal(52m, grayXl.OldPrice);
        Assert.Equal("Ranna", grayXl.Brand);
        // The variant's choices are specification lines too (Torob and Emalls show them).
        Assert.Contains(grayXl.Specs, s => s.Value == grayXl.Options[1].Value);
        Assert.True(hoodie.Single(i => i.Id == "DEMO-FSH-003-BG-M").InStock);

        var phone = items.Single(i => i.Id == "DEMO-PHN-001");
        Assert.Null(phone.GroupId);
        Assert.Null(phone.VariantLabel);
        Assert.StartsWith("http://localhost:3000/", phone.Images[0], StringComparison.Ordinal);
        Assert.Equal("Orvia", phone.Brand);
        Assert.NotEmpty(phone.Specs);
        // Newest product first.
        Assert.Equal(items.Select(i => i.Number).OrderDescending(), items.Select(i => i.Number));
    }

    [Fact]
    public async Task Prices_are_converted_like_the_storefront_and_untranslated_products_stay_out()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var phone = await db.Products.AsNoTracking().SingleAsync(p => p.SKU == "DEMO-PHN-001");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM product_translations WHERE locale = 'en' AND product_id = {0}", phone.Id);
        var usd = new PublicCurrency("USD", "$", 2, 0.05m, 1.0837m);

        var english = await Catalog(db).ItemsAsync("en", usd);
        Assert.DoesNotContain(english, i => i.Id == "DEMO-PHN-001");
        var persian = await Catalog(db).ItemsAsync("fa", usd);
        var item = persian.Single(i => i.Id == "DEMO-PHN-001");
        Assert.Equal(CurrencyConversion.Convert(phone.Price, usd), item.Price);
        Assert.Equal(CurrencyConversion.Convert(phone.CompareAtPrice!.Value, usd), item.OldPrice);
        Assert.Contains("/fa/p/", item.Link, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Built_lists_are_kept_for_a_few_minutes()
    {
        await SeedDemoAsync();
        var cache = new FeedItemCache(Database.Clock);
        await using var db = Database.CreateContext();
        var first = await Catalog(db, cache).ItemsAsync("fa", Eur);
        Assert.Same(first, await Catalog(db, cache).ItemsAsync("fa", Eur));
        Assert.NotSame(first, await Catalog(db, cache).ItemsAsync("fa", Eur with { Rate = 2 }));

        Database.Clock.Advance(FeedItemCache.Lifetime);
        Assert.NotSame(first, await Catalog(db, cache).ItemsAsync("fa", Eur));
        cache.Clear();
    }

    [Fact]
    public void Ids_and_spec_values_are_never_empty_or_odd()
    {
        Assert.Equal("1042", FeedCatalog.IdOf(" ", 1042));
        Assert.Equal("A-1", FeedCatalog.IdOf("A-1", 1042));
        Assert.Equal("6.5 inch", FeedCatalog.SpecValue(6.50m, " inch ", null));
        Assert.Equal("128", FeedCatalog.SpecValue(128m, null, null));
        Assert.Equal("Blue", FeedCatalog.SpecValue(null, null, " Blue "));
        Assert.Equal("", FeedCatalog.SpecValue(null, null, null));
    }
}

public sealed class FeedMarketTests
{
    private static CurrencySettings Offered(string baseCode, params PublicCurrency[] currencies) =>
        new(baseCode, currencies, new Dictionary<string, string>());

    [Fact]
    public void Toman_prices_come_from_the_shops_toman_else_from_rials()
    {
        var irt = new PublicCurrency("IRT", "تومان", 0, 1000, 0.1m);
        Assert.Equal(irt, FeedMarkets.Toman(Offered("IRR", new PublicCurrency("IRR", null, 0, 1, 1), irt)));
        Assert.Equal(new PublicCurrency("IRT", null, 0, 1, 0.1m), FeedMarkets.Toman(Offered("IRR", new PublicCurrency("IRR", null, 0, 1000, 1))));
        Assert.Equal(new PublicCurrency("IRT", null, 0, 1, 50_000m), FeedMarkets.Toman(Offered("EUR", new PublicCurrency("EUR", null, 2, 0.01m, 1), new PublicCurrency("IRR", null, 0, 1, 500_000m))));
        Assert.Null(FeedMarkets.Toman(Offered("EUR", new PublicCurrency("EUR", null, 2, 0.01m, 1), new PublicCurrency("USD", null, 2, 0.01m, 1.08m))));
        // Toman are whole numbers even if the shop shows decimals.
        Assert.Equal(0, FeedMarkets.Toman(Offered("IRT", new PublicCurrency("IRT", null, 2, 0.01m, 1)))!.Decimals);
    }
}

public sealed class ShoppingFeedXmlTests
{
    private static readonly XNamespace G = ShoppingFeedXml.Namespace;
    private static readonly PublicCurrency Eur = new("EUR", "€", 2, 0.01m, 1);
    private static readonly DateTime Now = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    internal static FeedItem Item(string id = "A-1", string? group = null, decimal price = 39, decimal? old = null, bool inStock = true) => new(
        id, group, 1042, "Hoodie", group is null ? null : "Gray, XL", group is null ? "Soft & warm" : null, $"https://shop.test/en/p/1042/hoodie?sku={id}",
        ["https://shop.test/a.webp", "https://shop.test/b.webp"], price, old, old is null ? null : Now.AddDays(3), inStock, "Ranna", null, null, 450,
        "Fashion", "Hoodies", group is null ? [] : [new FeedOption("color", "Colour", "Gray"), new FeedOption("size", "Size", "XL"), new FeedOption("fit", "Fit", "Loose")],
        [new FeedSpec("Material", "Cotton")], Now.AddDays(-30), Now.AddDays(-1));

    private static XElement Only(string xml) => XDocument.Parse(xml).Descendants("item").Single();

    [Fact]
    public void Google_items_carry_the_offer_the_variant_and_the_missing_identifiers()
    {
        var xml = ShoppingFeedXml.Write([Item("A-1-GR-XL", group: "A-1", old: 52)], Eur, ShoppingDialect.Google, "Shop", "https://shop.test/en", Now);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", xml, StringComparison.Ordinal);
        var item = Only(xml);
        Assert.Equal("Hoodie – Gray, XL", item.Element(G + "title")!.Value);
        Assert.Equal("52.00 EUR", item.Element(G + "price")!.Value);
        Assert.Equal("39.00 EUR", item.Element(G + "sale_price")!.Value);
        Assert.Equal("2026-12-16T10:00Z/2026-12-19T10:00Z", item.Element(G + "sale_price_effective_date")!.Value);
        Assert.Equal("in_stock", item.Element(G + "availability")!.Value);
        Assert.Equal("A-1", item.Element(G + "item_group_id")!.Value);
        Assert.Equal("Gray", item.Element(G + "color")!.Value);
        Assert.Equal("XL", item.Element(G + "size")!.Value);
        Assert.Null(item.Element(G + "fit"));
        Assert.Equal("no", item.Element(G + "identifier_exists")!.Value);
        Assert.Equal("Fashion > Hoodies", item.Element(G + "product_type")!.Value);
        Assert.Equal("450 g", item.Element(G + "shipping_weight")!.Value);
        Assert.Equal("https://shop.test/b.webp", item.Element(G + "additional_image_link")!.Value);
        // No description: Google does without one.
        Assert.Null(item.Element(G + "description"));
    }

    [Fact]
    public void Meta_writes_availability_with_a_space_and_always_a_description()
    {
        var item = Only(ShoppingFeedXml.Write([Item(group: "A", inStock: false) with { Gtin = "4006381333931" }], Eur, ShoppingDialect.Meta, "Shop", "https://shop.test/en", Now));
        Assert.Equal("out of stock", item.Element(G + "availability")!.Value);
        Assert.Equal("Hoodie – Gray, XL", item.Element(G + "description")!.Value);
        Assert.Equal("39.00 EUR", item.Element(G + "price")!.Value);
        Assert.Null(item.Element(G + "sale_price"));
        Assert.Null(item.Element(G + "identifier_exists"));
        Assert.Equal("4006381333931", item.Element(G + "gtin")!.Value);
        // A GTIN is enough: no brand is made up.
        Assert.Null(Only(ShoppingFeedXml.Write([Item() with { Brand = null, Gtin = "4006381333931" }], Eur, ShoppingDialect.Meta, "Shop", "https://shop.test/en", Now)).Element(G + "brand"));
    }

    [Fact]
    public void Meta_names_the_shop_as_brand_when_an_item_has_no_brand_gtin_or_mpn()
    {
        var unbranded = Item() with { Brand = null };
        Assert.Equal("My Shop", Only(ShoppingFeedXml.Write([unbranded], Eur, ShoppingDialect.Meta, "My Shop", "https://shop.test/en", Now)).Element(G + "brand")!.Value);
        Assert.Equal("Ranna", Only(ShoppingFeedXml.Write([Item()], Eur, ShoppingDialect.Meta, "My Shop", "https://shop.test/en", Now)).Element(G + "brand")!.Value);
        // Google takes identifier_exists=no instead.
        var google = Only(ShoppingFeedXml.Write([unbranded], Eur, ShoppingDialect.Google, "My Shop", "https://shop.test/en", Now));
        Assert.Null(google.Element(G + "brand"));
        Assert.Equal("no", google.Element(G + "identifier_exists")!.Value);
    }

    [Fact]
    public void Texts_are_escaped_cleaned_and_cut()
    {
        var item = Only(ShoppingFeedXml.Write(
            [Item() with { Title = new string('x', 200), Description = "Soft & <warm>\u0001" }], Eur, ShoppingDialect.Google, "A & B", "https://shop.test/en", Now));
        Assert.Equal(ShoppingFeedXml.TitleMaxLength, item.Element(G + "title")!.Value.Length);
        Assert.Equal("Soft & <warm>", item.Element(G + "description")!.Value);
    }

    [Fact]
    public void Money_uses_the_currencys_decimals_and_rials_for_toman()
    {
        Assert.Equal("1234.50 EUR", ShoppingFeedXml.Money(1234.5m, Eur));
        Assert.Equal("1000 AMD", ShoppingFeedXml.Money(1000m, new PublicCurrency("AMD", null, 0, 10, 1)));
        Assert.Equal("258900000 IRR", ShoppingFeedXml.Money(25_890_000m, new PublicCurrency("IRT", null, 0, 1000, 0.1m)));
    }
}

/// <summary>Feeds over a SQLite shop with fixed items (the catalogue has its own tests).</summary>
public abstract class FeedServiceTestBase : IDisposable
{
    protected SqliteTestDatabase Database { get; } = new();

    protected StoreOptions Store { get; set; } = new() { Locales = "fa,en", DefaultLocale = "fa", Currency = "IRR", PublicUrl = "https://www.shop.test" };

    protected List<FeedItem> Items { get; } = [];

    public void Dispose()
    {
        Database.Dispose();
        GC.SuppressFinalize(this);
    }

    protected async Task AddCurrencyAsync(string code, decimal rate, int decimals = 0, decimal step = 1)
    {
        await using var db = Database.CreateContext();
        db.Currencies.Add(new Currency { Code = code, Decimals = decimals, RoundingStep = step, Rate = rate, IsEnabled = true });
        await db.SaveChangesAsync();
    }

    protected FeedMarkets Markets(AppDbContext db) =>
        new(new CurrencyService(db, Options.Create(Store), new NoExchangeRateSource(), Database.Clock), Options.Create(Store));

    private FixedCatalog? _catalog;

    protected FixedCatalog Catalog => _catalog ??= new FixedCatalog(Items);

    protected static FeedRequest Call(string? body = null, Dictionary<string, string>? parameters = null, Dictionary<string, string>? headers = null) =>
        new(null, null, parameters ?? [], body, headers ?? []);

    protected static JsonElement Json(FeedResult result) => JsonElement.Parse(result.Body);

    /// <summary>Remembers the language and currency it was asked for.</summary>
    protected sealed class FixedCatalog(List<FeedItem> items) : IFeedCatalog
    {
        public (string Locale, PublicCurrency Currency)? LastAsked { get; private set; }

        public Task<IReadOnlyList<FeedItem>> ItemsAsync(string locale, PublicCurrency currency, CancellationToken cancellationToken = default)
        {
            LastAsked = (locale, currency);
            return Task.FromResult<IReadOnlyList<FeedItem>>(items);
        }
    }
}

public sealed class TorobFeedTests : FeedServiceTestBase
{
    private sealed class Tokens(bool valid) : ITorobTokens
    {
        public string? Audience { get; private set; }

        public bool IsValid(string? token, string? version, string audience)
        {
            Audience = audience;
            return valid && token == "jwt";
        }
    }

    private static Dictionary<string, string> Signed => new() { [TorobFeed.TokenHeader] = "jwt", [TorobFeed.TokenVersionHeader] = "1" };

    private TorobFeed Feed(AppDbContext db, bool valid = true) => new(Catalog, Markets(db), new Tokens(valid), Options.Create(Store));

    [Fact]
    public async Task A_page_lists_100_items_in_toman_with_zero_for_sold_out_ones()
    {
        for (var n = 0; n < 150; n++)
            Items.Add(ShoppingFeedXmlTests.Item($"S-{n}", price: 2_589_000 + n) with { Number = 1000 + n, AddedUtc = DateTime.UtcNow.AddMinutes(-n) });
        Items[0] = Items[0] with { InStock = false, OldPrice = 3_000_000 };
        Items[1] = Items[1] with { OldPrice = 3_000_000, GroupId = "S", VariantLabel = "Gray" };
        await using var db = Database.CreateContext();

        var first = Json(await Feed(db).RespondAsync(Call("""{"page": 1, "sort": "date_added_desc"}""", headers: Signed)));
        Assert.Equal("torob_api_v3", first.GetProperty("api_version").GetString());
        Assert.Equal(1, first.GetProperty("current_page").GetInt32());
        Assert.Equal(150, first.GetProperty("total").GetInt32());
        Assert.Equal(2, first.GetProperty("max_pages").GetInt32());
        var products = first.GetProperty("products");
        Assert.Equal(100, products.GetArrayLength());
        var soldOut = products[0];
        Assert.Equal("S-0", soldOut.GetProperty("page_unique").GetString());
        Assert.Equal(0, soldOut.GetProperty("current_price").GetInt64());
        Assert.False(soldOut.TryGetProperty("old_price", out _));
        Assert.False(soldOut.GetProperty("availability").GetBoolean());
        var variant = products[1];
        Assert.Equal(2_589_001, variant.GetProperty("current_price").GetInt64());
        Assert.Equal(3_000_000, variant.GetProperty("old_price").GetInt64());
        Assert.Equal("S", variant.GetProperty("product_group_id").GetString());
        Assert.Equal("Gray", variant.GetProperty("subtitle").GetString());
        Assert.Equal("Cotton", variant.GetProperty("spec").GetProperty("Material").GetString());
        Assert.Equal("Hoodies", variant.GetProperty("category_name").GetString());
        Assert.EndsWith("+00:00", variant.GetProperty("date_added").GetString(), StringComparison.Ordinal);

        Assert.Equal(50, Json(await Feed(db).RespondAsync(Call("""{"page": 2, "sort": "product_id_desc"}""", headers: Signed))).GetProperty("products").GetArrayLength());
        // Persian texts, prices in toman from the base rials.
        Assert.Equal(("fa", new PublicCurrency("IRT", null, 0, 1, 0.1m)), Catalog.LastAsked);
    }

    [Fact]
    public async Task Cursor_pages_and_single_lookups_answer_like_the_spec()
    {
        for (var n = 0; n < 120; n++)
            Items.Add(ShoppingFeedXmlTests.Item($"S-{n}") with { Number = 2000 - n, Link = $"https://www.shop.test/fa/p/{2000 - n}/x" });
        Items.Add(ShoppingFeedXmlTests.Item("V-2", group: "V") with { Number = 3000, Link = "https://www.shop.test/fa/p/3000/x?sku=V-2" });
        Items.Add(ShoppingFeedXmlTests.Item("V-1", group: "V") with { Number = 3000, Link = "https://www.shop.test/fa/p/3000/x?sku=V-1" });
        await using var db = Database.CreateContext();
        var feed = Feed(db);

        var page = Json(await feed.RespondAsync(Call("""{"sort": "product_id_desc"}""", headers: Signed)));
        Assert.False(page.TryGetProperty("current_page", out _));
        Assert.Equal("2", page.GetProperty("next_cursor").GetString());
        var last = Json(await feed.RespondAsync(Call("""{"sort": "product_id_desc", "cursor": "2"}""", headers: Signed)));
        Assert.Equal(JsonValueKind.Null, last.GetProperty("next_cursor").ValueKind);
        Assert.Equal(22, last.GetProperty("products").GetArrayLength());

        var byUrl = Json(await feed.RespondAsync(Call("""{"page_urls": ["https://www.shop.test/fa/p/3000/x", "https://www.shop.test/fa/p/1999/y", "https://other.test/fa/p/1998/z"]}""", headers: Signed)));
        Assert.Equal(["V-2", "V-1", "S-1"], byUrl.GetProperty("products").EnumerateArray().Select(p => p.GetProperty("page_unique").GetString()));
        var oneVariant = Json(await feed.RespondAsync(Call("""{"page_urls": ["https://www.shop.test/fa/p/3000/x?sku=V-1"]}""", headers: Signed)));
        Assert.Equal("V-1", oneVariant.GetProperty("products")[0].GetProperty("page_unique").GetString());
        var gone = Json(await feed.RespondAsync(Call("""{"page_uniques": ["nope"]}""", headers: Signed)));
        Assert.Equal(0, gone.GetProperty("total").GetInt32());
        Assert.Equal(1, gone.GetProperty("max_pages").GetInt32());
    }

    [Fact]
    public async Task Calls_without_Torobs_token_or_a_valid_body_are_refused()
    {
        await using var db = Database.CreateContext();
        var tokens = new Tokens(valid: true);
        var feed = new TorobFeed(Catalog, Markets(db), tokens, Options.Create(Store));

        Assert.Equal(401, (await feed.RespondAsync(Call("""{"page": 1, "sort": "date_added_desc"}"""))).Status);
        // The token must be made for the shop's host (with its port when it has one).
        Assert.Equal("www.shop.test", tokens.Audience);
        Assert.Equal(401, (await Feed(db, valid: false).RespondAsync(Call("""{"page": 1, "sort": "date_added_desc"}""", headers: Signed))).Status);
        var missing = await feed.RespondAsync(Call("{}", headers: Signed));
        Assert.Equal(400, missing.Status);
        Assert.Equal("sort parameter is not provided", Json(missing).GetProperty("error").GetString());
        Assert.Equal(400, (await feed.RespondAsync(Call("not json", headers: Signed))).Status);
    }

    [Theory]
    [InlineData("""{"page": 1, "sort": "date_updated_desc"}""", null)]
    [InlineData("""{"page": 0, "sort": "date_added_desc"}""", "page must be a whole number from 1")]
    [InlineData("""{"page": 1, "sort": "price"}""", "sort must be date_added_desc, date_updated_desc or product_id_desc")]
    [InlineData("""{"sort": "date_added_desc"}""", "page parameter is not provided")]
    [InlineData("""{"sort": "product_id_desc", "cursor": "x"}""", "cursor is not valid")]
    [InlineData("""{"page_urls": []}""", "page_urls must list 1 to 100 addresses")]
    [InlineData("""{"page_uniques": [1]}""", "page_uniques must list 1 to 100 ids")]
    public void Bodies_are_read_strictly(string body, string? error) => Assert.Equal(error, TorobFeed.Parse(body)!.Error);

    [Fact]
    public async Task Without_rial_or_toman_prices_there_is_no_Torob_feed()
    {
        Store = new StoreOptions { Locales = "en", DefaultLocale = "en", Currency = "EUR", PublicUrl = "https://shop.test" };
        await using var db = Database.CreateContext();
        Assert.Equal(404, (await Feed(db).RespondAsync(Call("""{"page": 1, "sort": "date_added_desc"}""", headers: Signed))).Status);

        // An offered rial makes toman: the language is the default one when the shop has no Persian.
        await AddCurrencyAsync("IRR", 500_000m);
        await using var again = Database.CreateContext();
        Assert.Equal(200, (await Feed(again).RespondAsync(Call("""{"page": 1, "sort": "date_added_desc"}""", headers: Signed))).Status);
        Assert.Equal("en", Catalog.LastAsked!.Value.Locale);
        Assert.Equal(50_000m, Catalog.LastAsked!.Value.Currency.Rate);
    }
}

public sealed class EmallsFeedTests : FeedServiceTestBase
{
    [Fact]
    public async Task Emalls_gets_its_plugins_answer_page_by_page_in_toman()
    {
        for (var n = 0; n < 30; n++)
            Items.Add(ShoppingFeedXmlTests.Item($"E-{n}", price: 1000 + n) with { Number = 100 + n });
        Items[29] = Items[29] with { GroupId = "E", VariantLabel = "Gray", OldPrice = 2000, InStock = false };
        await using var db = Database.CreateContext();
        var feed = new EmallsFeed(Catalog, Markets(db), Options.Create(Store));

        var answer = await feed.RespondAsync(Call(parameters: new() { ["token"] = "t-1", ["page"] = "1", ["limit"] = "20" }));
        var page = Json(answer);
        Assert.Equal(30, page.GetProperty("count").GetInt32());
        Assert.Equal(2, page.GetProperty("max_pages").GetInt32());
        Assert.Equal("t-1", page.GetProperty("TokenSendByEmalls").GetString());
        Assert.Equal("shop.test", page.GetProperty("metadata").GetProperty("shop_domain").GetString());
        var products = page.GetProperty("products");
        Assert.Equal(20, products.GetArrayLength());
        var newest = products[0];
        Assert.Equal("E-29", newest.GetProperty("page_unique").GetString());
        Assert.Equal(129, newest.GetProperty("parent_id").GetInt64());
        Assert.Equal("variation", newest.GetProperty("product_type").GetString());
        Assert.Equal("outofstock", newest.GetProperty("availability").GetString());
        Assert.Equal(1029, newest.GetProperty("current_price").GetInt64());
        Assert.Equal(2000, newest.GetProperty("old_price").GetInt64());
        Assert.Equal("Cotton", newest.GetProperty("spec")[0].GetProperty("Material").GetString());
        var simple = products[1];
        Assert.Equal(0, simple.GetProperty("parent_id").GetInt64());
        Assert.Equal(simple.GetProperty("current_price").GetInt64(), simple.GetProperty("old_price").GetInt64());
        Assert.Equal("instock", simple.GetProperty("availability").GetString());
        Assert.Equal("https://shop.test/a.webp", simple.GetProperty("image_link").GetString());

        // A limit above 100 is cut to 100 (like the plugin); no token, no answer.
        var all = Json(await feed.RespondAsync(Call(parameters: new() { ["token"] = "t-1", ["limit"] = "500" })));
        Assert.Equal(30, all.GetProperty("products").GetArrayLength());
        Assert.Equal(401, (await feed.RespondAsync(Call())).Status);
    }

    [Fact]
    public void The_shop_domain_is_written_without_www() => Assert.Equal("shop.test", EmallsFeed.ShopDomain("https://www.shop.test:8443/"));
}

public sealed class ProductFeedServiceTests : FeedServiceTestBase
{
    private ProductFeedService Service(AppDbContext db, StoreSettingsState settings) =>
        new([
            new GoogleShoppingFeed(Catalog, Markets(db), settings, Options.Create(Store), Database.Clock),
            new MetaCatalogFeed(Catalog, Markets(db), settings, Options.Create(Store), Database.Clock),
            new EmallsFeed(Catalog, Markets(db), Options.Create(Store)),
        ], settings);

    [Fact]
    public async Task A_feed_answers_only_when_on_and_in_a_language_and_currency_the_shop_offers()
    {
        Items.Add(ShoppingFeedXmlTests.Item());
        await AddCurrencyAsync("EUR", 0.0000021m, 2, 0.01m);
        await using var db = Database.CreateContext();
        var settings = TestStoreSettings.For(Store);
        var service = Service(db, settings);

        var google = await service.RespondAsync(FeedKeys.Google, FeedKind.File, FeedRequest.File("en", "eur"));
        Assert.Equal(200, google.Status);
        Assert.Equal(FeedResult.XmlType, google.ContentType);
        Assert.Contains("<g:price>39.00 EUR</g:price>", google.Body, StringComparison.Ordinal);
        Assert.Equal("en", Catalog.LastAsked!.Value.Locale);
        Assert.Contains("<link>https://www.shop.test/en</link>", google.Body, StringComparison.Ordinal);

        Assert.Equal(404, (await service.RespondAsync(FeedKeys.Google, FeedKind.File, FeedRequest.File("de", "EUR"))).Status);
        Assert.Equal(404, (await service.RespondAsync(FeedKeys.Google, FeedKind.File, FeedRequest.File("en", "USD"))).Status);
        Assert.Equal(404, (await service.RespondAsync("nope", FeedKind.File, FeedRequest.File("en", "EUR"))).Status);
        // Emalls is called, not downloaded.
        Assert.Equal(404, (await service.RespondAsync(FeedKeys.Emalls, FeedKind.File, FeedRequest.File("fa", "IRR"))).Status);

        settings.Update(StoreSettingsValues.Defaults with { FeedsOff = [FeedKeys.Google] });
        Assert.Equal(404, (await service.RespondAsync(FeedKeys.Google, FeedKind.File, FeedRequest.File("en", "EUR"))).Status);
        Assert.Equal(200, (await service.RespondAsync(FeedKeys.Meta, FeedKind.File, FeedRequest.File("en", "EUR"))).Status);
    }
}

public sealed class FeedAdminServiceTests : FeedServiceTestBase
{
    [Fact]
    public async Task The_admin_sees_every_address_and_turns_feeds_off_and_on()
    {
        Store = new StoreOptions { Locales = "en,de", DefaultLocale = "en", Currency = "EUR", PublicUrl = "https://shop.test/" };
        await AddCurrencyAsync("USD", 1.08m, 2, 0.01m);
        await using var db = Database.CreateContext();
        var settings = TestStoreSettings.For(Store);
        var markets = Markets(db);
        var store = Options.Create(Store);
        var feeds = new ProductFeedService(
            [
                new GoogleShoppingFeed(Catalog, markets, settings, store, Database.Clock),
                new TorobFeed(Catalog, markets, new NoTokens(), store),
            ], settings);
        var storeSettings = new StoreSettingsService(db, settings, store, Options.Create(new OnlineShop.Application.Accounts.AuthOptions()),
            new FixedSmsCapability(false), new NoLogins(), []);
        var admin = new FeedAdminService(feeds, new CurrencyService(db, store, new NoExchangeRateSource(), Database.Clock), settings, storeSettings, store);

        var list = await admin.ListAsync();
        var google = list.Single(f => f.Key == FeedKeys.Google);
        Assert.True(google.On && google.Available);
        Assert.Equal(FeedKind.File, google.Kind);
        Assert.Equal(
            ["https://shop.test/api/v1/feeds/google/en/EUR.xml", "https://shop.test/api/v1/feeds/google/en/USD.xml", "https://shop.test/api/v1/feeds/google/de/EUR.xml", "https://shop.test/api/v1/feeds/google/de/USD.xml"],
            google.Addresses.Select(a => a.Url));
        var torob = list.Single(f => f.Key == FeedKeys.Torob);
        // A shop without rial or toman prices cannot serve Torob.
        Assert.False(torob.Available);
        Assert.Equal(["https://shop.test/api/v1/feeds/torob"], torob.Addresses.Select(a => a.Url));

        var saved = await admin.SaveAsync(new SaveFeedsRequest([FeedKeys.Torob]));
        Assert.True(saved.IsSuccess);
        Assert.False(saved.Value.Single(f => f.Key == FeedKeys.Torob).On);
        Assert.False(settings.FeedOn(FeedKeys.Torob));
        Assert.Equal("torob", (await db.StoreSettings.AsNoTracking().SingleAsync()).DisabledFeeds);

        var refused = await admin.SaveAsync(new SaveFeedsRequest(["bing"]));
        Assert.Equal(StoreSettingsErrors.KeysInvalid, refused.Error!.Code);
        Assert.True((await admin.SaveAsync(new SaveFeedsRequest([]))).Value.All(f => f.On));
    }

    private sealed class NoLogins : OnlineShop.Application.Accounts.IExternalLoginProviders
    {
        public IReadOnlyList<string> Configured => [];
        public IReadOnlyList<string> Enabled => [];
    }

    private sealed class NoTokens : ITorobTokens
    {
        public bool IsValid(string? token, string? version, string audience) => false;
    }
}
