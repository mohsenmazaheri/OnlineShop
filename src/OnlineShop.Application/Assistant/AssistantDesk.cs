using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Catalog.Compare;
using OnlineShop.Application.Common;
using OnlineShop.Application.Content;
using OnlineShop.Application.Payments;
using OnlineShop.Application.Pricing;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Content;

namespace OnlineShop.Application.Assistant;

/// <summary>One question's view of the shop: its tools, and what they gave.</summary>
public sealed class AssistantDesk
{
    /// <summary>Products a search gives the model; more would only fill its memory.</summary>
    public const int MaxFound = 6;

    /// <summary>Products shown under an answer.</summary>
    public const int MaxShown = 4;

    /// <summary>Small models leave the words out now and then, and would then say the shop has only these.</summary>
    private const string NotAll = "Only a few of all the shop's products. If the customer wants a kind of product, search again with its name as the query before you answer; never conclude from this list that something is missing.";

    private const int MaxResult = 7000;

    /// <summary>Single words tried after a text that found nothing, and the shortest one worth it.</summary>
    private const int MaxWords = 3;
    private const int MinWord = 3;
    private const int MaxText = 700;
    private const int MaxPage = 3500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // Persian letters as they are (escapes would cost the model six times as much to read).
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly AssistantSources _shop;
    private readonly Dictionary<long, string> _seen = [];
    private List<long> _last = [];
    private int _asked;
    private int _found;

    internal AssistantDesk(AssistantSources shop, AssistantAsker asker, AssistantMoney money)
    {
        _shop = shop;
        Asker = asker;
        Money = money;
        Tools =
        [
            Tool("search_products", "Find products of the shop by words and limits. Returns name, price, stock, rating and main features.", """
                {"type":"object","properties":{
                "query":{"type":"string","description":"The kind of product or its name in one to three words, in the customer's language, without prices or adjectives. 'all' only when the customer named no kind of product."},
                "min_price":{"type":"number","description":"Lowest price, as a full number (20 million = 20000000)."},
                "max_price":{"type":"number","description":"Highest price, as a full number (20 million = 20000000)."},
                "in_stock":{"type":"boolean","description":"Only products that can be bought now."},
                "discounted":{"type":"boolean","description":"Only products on sale."},
                "sort":{"type":"string","enum":["relevance","cheapest","most_expensive","newest","best_rated","biggest_discount"]}},"required":["query"]}
                """, SearchAsync),
            Tool("get_product", "All about one product: description, features, variants with prices and stock.", """
                {"type":"object","properties":{"number":{"type":"integer","description":"The product's number from search_products."}},"required":["number"]}
                """, ProductAsync),
            Tool("compare_products", "The differences between two to four products, feature by feature.", """
                {"type":"object","properties":{"numbers":{"type":"array","items":{"type":"integer"},"description":"Product numbers from search_products."}},"required":["numbers"]}
                """, CompareAsync),
            Tool("get_shop_info", "Delivery methods with cost and duration, returns, ways to pay, contact, and the shop's pages.", """
                {"type":"object","properties":{}}
                """, ShopInfoAsync),
            Tool("read_page", "The text of one of the shop's pages (terms, privacy, returns, about us).", """
                {"type":"object","properties":{"page":{"type":"string","description":"The page's id from get_shop_info."}},"required":["page"]}
                """, PageAsync),
            Tool("get_my_orders", "The customer's own orders: status, delivery and tracking. Without a number: the latest ones.", """
                {"type":"object","properties":{"number":{"type":"integer","description":"An order number the customer named."}}}
                """, OrdersAsync),
            Tool("offer_human", "Offer the customer a person of the shop: you cannot help, or they ask for a person or are upset.", """
                {"type":"object","properties":{}}
                """, HumanAsync),
        ];
    }

    public AssistantAsker Asker { get; }

    public AssistantMoney Money { get; }

    public IReadOnlyList<AssistantTool> Tools { get; }

    /// <summary>The model wants a person of the shop to go on.</summary>
    public bool OfferHuman { get; private set; }

    /// <summary>Tools were asked and none of them found anything.</summary>
    public bool FoundNothing => _asked > 0 && _found == 0;

    /// <summary>The products to show under the answer: those it names, else the first ones of its last search.</summary>
    public IReadOnlyList<long> ToShow(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var text = Seo.SearchText.Normalize(answer);
        var named = _seen.Where(p => Seo.SearchText.Normalize(p.Value) is { Length: > 0 } name && text.Contains(name, StringComparison.Ordinal))
            .OrderBy(p => text.IndexOf(Seo.SearchText.Normalize(p.Value), StringComparison.Ordinal)).Select(p => p.Key).Take(MaxShown).ToList();
        return named.Count > 0 ? named : _last.Take(MaxShown).ToList();
    }

    private static AssistantTool Tool(string name, string description, string schema, Func<JsonElement, CancellationToken, Task<object>> work) =>
        new(name, description, JsonElement.Parse(schema), async (arguments, ct) =>
        {
            var json = JsonSerializer.Serialize(await work(arguments, ct), Json);
            return json.Length <= MaxResult ? json : json[..MaxResult];
        });

    private async Task<object> SearchAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        _asked++;
        var query = new BrowseQuery
        {
            Text = Text(arguments, "query") is { } words && !string.Equals(words, "all", StringComparison.OrdinalIgnoreCase) ? words[..Math.Min(words.Length, 100)] : null,
            MinPrice = Money.ToBase(Decimal(arguments, "min_price")),
            MaxPrice = Money.ToBase(Decimal(arguments, "max_price")),
            InStock = Flag(arguments, "in_stock"),
            Discounted = Flag(arguments, "discounted"),
            Sort = Text(arguments, "sort") switch
            {
                "cheapest" => BrowseSort.PriceAsc,
                "most_expensive" => BrowseSort.PriceDesc,
                "newest" => BrowseSort.Newest,
                "best_rated" => BrowseSort.Rating,
                "biggest_discount" => BrowseSort.Discount,
                _ => null,
            },
        };
        var result = await BrowseAsync(query, cancellationToken);
        if (result is { Items.Count: > 0 })
            return await FoundAsync(result.Items, result.Total, query.Text is null && result.Total > MaxFound ? NotAll : null, cancellationToken);

        // Nothing: were it the limits, or the words? Then what a single one of the words finds, the longest first.
        var plain = query with { MinPrice = null, MaxPrice = null, InStock = false, Discounted = false };
        var without = query.HasFilters && query.Text is not null ? await BrowseAsync(plain, cancellationToken) : result;
        if (query.HasFilters && without is { Items.Count: > 0 })
            return await FoundAsync(without.Items.OrderBy(p => p.Price).ToList(), without.Total, "Nothing within these limits. These products are outside them; say so.", cancellationToken);
        foreach (var word in SingleWords(query.Text))
        {
            if (await BrowseAsync(query with { Text = word }, cancellationToken) is { Items.Count: > 0 } some)
                return await FoundAsync(some.Items, some.Total, $"Nothing matches all the words. These match only \"{word}\".", cancellationToken);
        }
        _last = [];
        return new { found = 0, note = "The shop has nothing like this.", did_you_mean = without?.Search?.DidYouMean };
    }

    /// <summary>The words of a text of several, the longest (most telling) first; a single word was asked already.</summary>
    private static List<string> SingleWords(string? text)
    {
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length < 2 ? [] : words.Where(w => w.Length >= MinWord).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(w => w.Length).Take(MaxWords).ToList();
    }

    private async Task<BrowseResult?> BrowseAsync(BrowseQuery query, CancellationToken cancellationToken) =>
        await _shop.Browse.BrowseAsync(query, Asker.Locale, cancellationToken) is { IsSuccess: true } result ? result.Value : null;

    private async Task<object> FoundAsync(IReadOnlyList<ProductCard> cards, int total, string? note, CancellationToken cancellationToken)
    {
        _found++;
        var list = new List<object>();
        foreach (var card in cards.Take(MaxFound))
        {
            _seen[card.Number] = card.Name;
            var detail = await _shop.Products.GetAsync(card.Number, Asker.Locale, _shop.Store.Value.DefaultLocale, cancellationToken);
            list.Add(new
            {
                number = card.Number,
                name = card.Name,
                price = Money.Price(card.Price),
                old_price = card.CompareAtPrice is { } old ? Money.Price(old) : null,
                in_stock = card.InStock,
                rating = card.RatingCount > 0 ? Rating(card.RatingAverage, card.RatingCount) : null,
                features = detail.IsSuccess ? Features(detail.Value.Specs.Where(s => s.InSummary).Take(6)) : null,
            });
        }
        _last = cards.Take(MaxFound).Select(c => c.Number).ToList();
        return new { found = total, note, products = list };
    }

    private async Task<object> ProductAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        _asked++;
        if (Decimal(arguments, "number") is not { } number || number < 1 || number > long.MaxValue
            || await _shop.Products.GetAsync((long)number, Asker.Locale, _shop.Store.Value.DefaultLocale, cancellationToken) is not { IsSuccess: true } result)
            return new { error = "No product with this number. Use search_products first." };
        _found++;
        var p = result.Value;
        _seen[p.Number] = p.Name;
        _last = [p.Number];
        var axes = p.VariantAxes.ToDictionary(a => a.Code, a => a.Options.ToDictionary(o => o.Code, o => o.Value, StringComparer.Ordinal), StringComparer.Ordinal);
        return new
        {
            number = p.Number,
            name = p.Name,
            brand = p.Brand?.Name,
            price = Money.Price(p.Price),
            old_price = p.CompareAtPrice is { } old ? Money.Price(old) : null,
            in_stock = p.InStock,
            rating = p.RatingCount > 0 ? Rating(p.RatingAverage, p.RatingCount) : null,
            description = Short(p.Description, MaxText),
            features = Features(p.Specs.Take(25)),
            variants = p.Variants.Count == 0 ? null : p.Variants.Take(12).Select(v => new
            {
                choice = string.Join(", ", v.Options.Select(o => axes.GetValueOrDefault(o.Axis)?.GetValueOrDefault(o.Option) ?? o.Option)),
                price = Money.Price(v.Price),
                in_stock = v.InStock,
            }).ToList(),
        };
    }

    private async Task<object> CompareAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        _asked++;
        var numbers = arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("numbers", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(n => long.TryParse(n.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0)
                .Where(n => n > 0).Distinct().Take(ProductComparisonService.MaxProducts).ToList()
            : [];
        var table = numbers.Count < 2 ? null : await _shop.Comparison.CompareAsync(numbers, Asker.Locale, cancellationToken);
        if (table is null || table.Products.Count < 2)
            return new { error = "Give two to four product numbers from search_products." };
        _found++;
        foreach (var p in table.Products)
            _seen[p.Number] = p.Name;
        _last = table.Products.Select(p => p.Number).ToList();
        return new
        {
            products = table.Products.Select(p => new
            {
                number = p.Number, name = p.Name, price = Money.Price(p.Price), in_stock = p.InStock, rating = p.RatingCount > 0 ? Rating(p.RatingAverage, p.RatingCount) : null,
            }).ToList(),
            differences = table.Groups.SelectMany(g => g.Rows).Where(r => r.Differs).Take(20)
                .ToDictionary(r => r.Name + (r.Unit is { Length: > 0 } unit ? $" ({unit})" : ""), r => r.Values.Select(Value).ToList(), StringComparer.Ordinal),
        };
    }

    private async Task<object> ShopInfoAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        _asked++;
        _found++;
        var locale = Asker.Locale;
        var methods = await _shop.Shipping.ActiveAsync(cancellationToken);
        var returns = (await _shop.Sales.GetAsync(cancellationToken)).ReturnDays;
        var where = _shop.Contact.Contact();
        var now = StoreTime.LocalOf(_shop.Clock.GetUtcNow().UtcDateTime, _shop.Settings.TimeZone);
        return new
        {
            now_in_the_shop = now.ToString("dddd HH:mm", CultureInfo.InvariantCulture),
            delivery = methods.Select(m =>
            {
                var text = m.Translations.FirstOrDefault(t => t.Locale == locale);
                return new
                {
                    name = text?.Name ?? m.Name,
                    note = Short(text is null ? m.Description : text.Description, 200),
                    pickup_in_shop = m.IsPickup ? true : (bool?)null,
                    cost = m.Cost == 0 && m.CostPerKg == 0 ? "free" : Money.Price(m.Cost),
                    extra_per_kg = m.CostPerKg > 0 ? Money.Price(m.CostPerKg) : null,
                    free_from_order_value = m.FreeOver is { } free ? Money.Price(free) : null,
                    days = m.MinDays is null && m.MaxDays is null ? null : m.MinDays == m.MaxDays ? $"{m.MinDays}" : $"{m.MinDays ?? 0}-{m.MaxDays ?? m.MinDays}",
                    only_to_countries = m.CountryList.Count > 0 ? m.CountryList : null,
                };
            }).ToList(),
            returns = returns > 0 ? $"within {returns} days after delivery, requested in the account or on the order page" : "no returns",
            pay_with = PaymentService.Offered(_shop.Gateways, _shop.Settings, _shop.Store.Value.Currency).Select(g => g.Name).ToList(),
            contact = new { phone = where.Phone, email = where.Email, address = where.Address },
            pages = (await _shop.Content.FooterAsync(locale, cancellationToken)).Select(p => new { page = p.Slug, title = p.Title }).ToList(),
        };
    }

    private async Task<object> PageAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        _asked++;
        var page = Text(arguments, "page") is { } slug ? await _shop.Content.GetAsync(ContentKind.Page, slug.Trim('/'), Asker.Locale, cancellationToken) : null;
        if (page is not { IsSuccess: true })
            return new { error = "No such page. get_shop_info lists them." };
        _found++;
        // The owner wrote these amounts ("free from 50 €"): an answer may repeat them.
        Money.Allow(page.Value.Body);
        return new { title = page.Value.Title, text = Short(page.Value.Body, MaxPage) };
    }

    private async Task<object> OrdersAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        _asked++;
        if (Asker.UserId is not { } userId)
        {
            _found++;
            return new { signed_in = false, note = "Ask the customer to sign in (Account); then you can look. Guests find their order through the link in their order email." };
        }
        if (Decimal(arguments, "number") is { } number && number is > 0 and < long.MaxValue)
        {
            if (await _shop.Orders.GetForCustomerAsync(userId, (long)number, cancellationToken) is not { } order)
                return new { error = "The customer has no order with this number." };
            _found++;
            return new
            {
                number = order.Number,
                status = order.Status.ToString(),
                ordered = Day(order.OrderedUtc),
                pay_until = order.Status == Domain.Sales.OrderStatus.Pending && order.PaymentDueUtc is { } due ? Moment(due) : null,
                total = Money.Of(order.Total, order.Currency, order.CurrencySymbol),
                items = order.Lines.Take(12).Select(l => $"{l.Quantity} x {l.Name}").ToList(),
                delivery = order.ShippingMethodName,
                carrier = order.TrackingCarrier,
                tracking_code = order.TrackingCode,
                returns = order.Returns.Count == 0 ? null : order.Returns.Select(r => r.Status.ToString()).ToList(),
                refunded = order.RefundedTotal > 0 ? Money.Of(order.RefundedTotal, order.Currency, order.CurrencySymbol) : null,
            };
        }
        var mine = await _shop.Orders.ListForCustomerAsync(userId, 1, cancellationToken);
        _found++;
        return new
        {
            count = mine.Total,
            orders = mine.Items.Take(5).Select(o => new
            {
                number = o.Number, status = o.Status.ToString(), ordered = Day(o.OrderedUtc), items = o.ItemCount,
                total = Money.Of(o.Total, o.Currency, o.CurrencySymbol),
            }).ToList(),
        };
    }

    private Task<object> HumanAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        OfferHuman = true;
        return Task.FromResult<object>(new { note = "The customer now sees a button to a person of the shop. Tell them in one sentence." });
    }

    private string Day(DateTime utc) => StoreTime.DateOf(utc, _shop.Settings.TimeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private string Moment(DateTime utc) => StoreTime.LocalOf(utc, _shop.Settings.TimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Rating(decimal average, int count) => string.Create(CultureInfo.InvariantCulture, $"{average:0.0} of 5 ({count} reviews)");

    private static List<string> Features(IEnumerable<ProductSpecLine> specs) => specs
        .Select(s => (s.Name, Value: s.Kind switch
        {
            SpecKind.Number => s.Number is { } number ? $"{number.ToString("0.####", CultureInfo.InvariantCulture)} {s.Unit}".Trim() : null,
            SpecKind.Boolean => s.Boolean is { } yes ? (yes ? "yes" : "no") : null,
            _ => s.Value,
        }))
        .Where(s => !string.IsNullOrWhiteSpace(s.Value)).Select(s => $"{s.Name}: {s.Value}").ToList();

    private static string Value(CompareValue value) =>
        value.Number is { } number ? number.ToString("0.####", CultureInfo.InvariantCulture)
        : value.Boolean is { } yes ? (yes ? "yes" : "no")
        : value.Texts.Count > 0 ? string.Join(", ", value.Texts) : "-";

    private static string? Short(string? text, int length) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var clean && clean.Length > length ? clean[..length] + "…" : clean;

    private static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim() : null;

    /// <summary>A number, also when a small model wrote it as text ("20,000,000").</summary>
    private static decimal? Decimal(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number)
            return value.TryGetDecimal(out var number) ? number : null;
        return value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var typed) ? typed : null;
    }

    private static bool Flag(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value)
        && (value.ValueKind == JsonValueKind.True || (value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase)));
}
