using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Common;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Search;

namespace OnlineShop.IntegrationTests;

/// <summary>
/// Listings counted by the engine's aggregations (phase 11c) must equal those counted in memory from the database:
/// every scope of the demo catalog with each sort, a second page, each kind of filter, filters together, a filter on a
/// spec the scope lacks, and an empty result with its relaxations. Then a stock change made by an atomic update reaches
/// the engine's copy on the worker's next run.
/// </summary>
public static class EngineListingScenario
{
    private sealed class DatabaseOnly : IListingEngine
    {
        public Task<ListingCounts?> TryCountAsync(ListingRequest request, string locale, CancellationToken cancellationToken = default) =>
            Task.FromResult<ListingCounts?>(null);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static async Task RunAsync(SearchEngineFactory factory, Func<Task> runWorker)
    {
        ArgumentNullException.ThrowIfNull(runWorker);
        var queries = await QueriesAsync(factory);
        Assert.True(queries.Count > 40, $"Only {queries.Count} listings to compare.");
        foreach (var (query, locale) in queries)
            await SameAsync(factory, query, locale);

        Guid productId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var sku = await db.Products.Where(p => p.IsPublished && p.Stock - p.Reserved > 0 && !p.Variants.Any() && p.SKU.StartsWith("DEMO-"))
                .OrderBy(p => p.PublicNumber).Select(p => p.SKU).FirstAsync();
            var item = (await StockItemLookup.FindAsync(db, sku)).Value;
            productId = item.ProductId;
            Assert.True((await scope.ServiceProvider.GetRequiredService<StockLedger>().SetTotalAsync(item, 0, "it-engine")).IsSuccess);
            Assert.True(await db.SearchEngineOutbox.AnyAsync(e => e.ProductId == productId));
        }
        await runWorker();
        await SameAsync(factory, new BrowseQuery { InStock = true }, "en");
        using var check = factory.Services.CreateScope();
        var counts = await check.ServiceProvider.GetRequiredService<IListingEngine>().TryCountAsync(
            new ListingRequest(null, null, null, [productId], [new StockFilter()], BrowseSort.Newest, 0, 10), "en");
        Assert.Equal(0, Assert.IsType<ListingCounts>(counts).Total);
    }

    /// <summary>The same listing through the engine and through the database, compared as JSON.</summary>
    private static async Task SameAsync(SearchEngineFactory factory, BrowseQuery query, string locale)
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var health = services.GetRequiredService<SearchEngineHealth>();
        Assert.True(health.CanServe(DateTime.UtcNow), "The engine is not serving.");
        var fromEngine = await services.GetRequiredService<IProductBrowse>().BrowseAsync(query, locale);
        // Still serving: the listing really came from the engine (a failure would have marked it down).
        Assert.True(health.CanServe(DateTime.UtcNow), $"The engine failed on {Describe(query, locale)}.");
        var fromDatabase = await ActivatorUtilities.CreateInstance<ProductBrowseService>(services, (IListingEngine)new DatabaseOnly()).BrowseAsync(query, locale);
        var expected = Serialize(fromDatabase);
        var actual = Serialize(fromEngine);
        if (expected != actual)
            Assert.Fail($"The engine's listing differs for {Describe(query, locale)}:\nDatabase: {expected}\nEngine:   {actual}");
    }

    private static string Serialize(Result<BrowseResult> result) =>
        result.IsSuccess ? JsonSerializer.Serialize(result.Value, Json) : result.Error!.Code;

    private static string Describe(BrowseQuery query, string locale) => $"{JsonSerializer.Serialize(query, Json)} ({locale})";

    /// <summary>Listings built from what the database shows for each scope (its facets give real filter values).</summary>
    private static async Task<List<(BrowseQuery Query, string Locale)>> QueriesAsync(SearchEngineFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<IApplicationDbContext>();
        var browse = ActivatorUtilities.CreateInstance<ProductBrowseService>(services, (IListingEngine)new DatabaseOnly());
        var categories = await db.Categories.OrderBy(c => c.Slug).Select(c => c.Slug).ToListAsync();
        var brands = await db.Brands.OrderBy(b => b.Name).Select(b => b.Slug).Take(2).ToListAsync();
        var name = await db.Products.Where(p => p.IsPublished && p.SKU.StartsWith("DEMO-")).OrderBy(p => p.PublicNumber)
            .SelectMany(p => p.Translations).Where(t => t.Locale == "en").Select(t => t.Name).FirstAsync();
        var word = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).First(w => w.Length >= 3);

        var scopes = new List<(BrowseQuery Query, string Locale)> { (new BrowseQuery(), "en"), (new BrowseQuery(), "fa"), (new BrowseQuery { Text = word }, "en") };
        scopes.AddRange(categories.Select(c => (new BrowseQuery { Category = c }, "en")));
        scopes.AddRange(brands.Select(b => (new BrowseQuery { Brand = b }, "en")));

        var everything = (await browse.BrowseAsync(new BrowseQuery(), "en")).Value;
        var anySpec = everything.Facets.Specs.FirstOrDefault(s => s.Kind == "Option" && s.Options.Count > 0);
        var queries = new List<(BrowseQuery, string)>();
        foreach (var (baseQuery, locale) in scopes)
        {
            var shown = (await browse.BrowseAsync(baseQuery, locale)).Value;
            var facets = shown.Facets;
            queries.Add((baseQuery, locale));
            foreach (var sort in Enum.GetValues<BrowseSort>())
                queries.Add((baseQuery with { Sort = sort }, locale));
            if (shown.Total > ProductBrowseService.PageSize)
                queries.Add((baseQuery with { Page = 2 }, locale));
            if (facets.Brands.Count > 0)
            {
                queries.Add((baseQuery with { Brands = [facets.Brands[0].Value] }, locale));
                queries.Add((baseQuery with { Brands = facets.Brands.Take(2).Select(b => b.Value).ToList(), InStock = true }, locale));
            }
            if (facets.Groups.Count > 0)
                queries.Add((baseQuery with { Groups = [Guid.Parse(facets.Groups[0].Value)] }, locale));
            if (facets.Price is { } price)
            {
                queries.Add((baseQuery with { MinPrice = price.Min, MaxPrice = (price.Min + price.Max) / 2 }, locale));
                // Nothing left: the relaxations say what each filter hides.
                queries.Add((baseQuery with { MinPrice = price.Max + 1, InStock = true }, locale));
            }
            queries.Add((baseQuery with { InStock = true }, locale));
            queries.Add((baseQuery with { Discounted = true }, locale));
            foreach (var spec in facets.Specs)
            {
                if (spec.Kind == "Option" && spec.Options.Count > 0)
                {
                    queries.Add((baseQuery with { Options = new Dictionary<string, IReadOnlyList<string>> { [spec.Code] = [spec.Options[0].Value] } }, locale));
                    queries.Add((baseQuery with
                    {
                        Options = new Dictionary<string, IReadOnlyList<string>> { [spec.Code] = spec.Options.Take(2).Select(o => o.Value).ToList() },
                        InStock = true,
                        Sort = BrowseSort.PriceAsc,
                    }, locale));
                }
                else if (spec.Kind == "Number" && spec.Min is { } min && spec.Max is { } max)
                {
                    queries.Add((baseQuery with { Ranges = new Dictionary<string, NumberRange> { [spec.Code] = new(min, (min + max) / 2) } }, locale));
                }
                else if (spec.Kind == "Boolean" && spec.YesCount > 0)
                {
                    queries.Add((baseQuery with { Flags = [spec.Code] }, locale));
                }
            }
            // A spec of the whole catalog that this scope may lack (then the filter is ignored), and an unknown option.
            if (anySpec is not null)
            {
                queries.Add((baseQuery with { Options = new Dictionary<string, IReadOnlyList<string>> { [anySpec.Code] = [anySpec.Options[0].Value] } }, locale));
                queries.Add((baseQuery with { Options = new Dictionary<string, IReadOnlyList<string>> { [anySpec.Code] = ["no-such-option"] } }, locale));
            }
        }
        return queries;
    }
}
