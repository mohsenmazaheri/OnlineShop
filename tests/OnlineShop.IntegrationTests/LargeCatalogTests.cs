using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Feeds;
using OnlineShop.Application.Search;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Search;
using OnlineShop.IntegrationTests.TestSupport;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Search;
using Xunit.Abstractions;

namespace OnlineShop.IntegrationTests;

/// <summary>
/// A shop with a large catalogue: the demo catalogue (five languages, specs, variants, images) cloned to
/// <c>IntegrationTests:LargeCatalogProducts</c> products (e.g. 20000). Runs only when that is set; without it the test
/// returns at once. <c>IntegrationTests:LargeCatalogDatabase</c> names a database to keep between runs (the catalogue is
/// then built once, which takes minutes); drop it by hand afterwards. <c>IntegrationTests:LargeCatalogEngine</c>
/// (OpenSearch or Elasticsearch, at <c>IntegrationTests:OpenSearchUrl</c> / <c>ElasticsearchUrl</c>) searches and counts
/// listings with that engine instead of the database (its indexes, prefix "it-large", are rebuilt when outdated).
/// </summary>
public sealed class LargeCatalogFactory() : ApiFactory(Setting("IntegrationTests:LargeCatalogDatabase"))
{
    public int Products { get; } = int.TryParse(Setting("IntegrationTests:LargeCatalogProducts"), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
        ? count
        : 0;

    /// <summary>The engine that searches and counts listings, or null for the database.</summary>
    public SearchProvider? Engine { get; } = Enum.TryParse<SearchProvider>(Setting("IntegrationTests:LargeCatalogEngine"), out var engine) && engine != SearchProvider.Postgres
        ? engine
        : null;

    private static string? Setting(string key) =>
        new ConfigurationBuilder().AddUserSecrets<ApiFactory>(optional: true).AddEnvironmentVariables().Build()[key] is { Length: > 0 } value ? value : null;

    protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides
    {
        get
        {
            var settings = new Dictionary<string, string?>
            {
                ["DemoCatalog:Enabled"] = "true",
                ["Store:Locales"] = "fa,en,hy,de,ar",
                // The index worker is not hosted in tests; the test works through the queue itself (and times it).
                ["Search:IndexIntervalSeconds"] = "3600",
                // Every query slower than this is in the test log with its SQL.
                ["Database:SlowQueryMilliseconds"] = "20",
            };
            if (Engine is { } engine)
            {
                settings["Search:Provider"] = engine.ToString();
                settings["Search:Engine:Url"] = Setting($"IntegrationTests:{engine}Url");
                settings["Search:Engine:IndexPrefix"] = "it-large";
            }
            return settings;
        }
    }
}

/// <summary>
/// Times the storefront's reads against the large catalogue and prints them (median and slowest of several calls,
/// after one warm-up call). The limits are generous: the test catches reads that grow with the catalogue, the printed
/// table is the measurement.
/// </summary>
public sealed class LargeCatalogTests(LargeCatalogFactory factory, ITestOutputHelper output) : IClassFixture<LargeCatalogFactory>
{
    private const int Calls = 5;

    [Fact]
    public async Task Storefront_reads_stay_fast_with_a_large_catalogue()
    {
        if (factory.Products == 0)
            return;

        using var client = factory.CreateClient();
        (await client.GetAsync("/health/ready")).EnsureSuccessStatusCode();

        var clock = Stopwatch.StartNew();
        var total = await CloneAsync(factory.Products);
        output.WriteLine($"Catalogue: {total} products, cloned in {clock.Elapsed.TotalSeconds:F1} s");
        clock.Restart();
        await IndexAsync();
        output.WriteLine($"Search index built in {clock.Elapsed.TotalSeconds:F1} s");
        if (factory.Engine is { } engine)
        {
            clock.Restart();
            await ActivatorUtilities.CreateInstance<SearchIndexWorker>(factory.Services).SyncEngineAsync(CancellationToken.None);
            Assert.True(factory.Services.GetRequiredService<SearchEngineHealth>().CanServe(DateTime.UtcNow), $"{engine} is not serving.");
            output.WriteLine($"{engine} indexes ready in {clock.Elapsed.TotalSeconds:F1} s; it searches and counts listings");
        }
        clock.Restart();
        await AnalyzeAsync();
        output.WriteLine($"ANALYZE in {clock.Elapsed.TotalSeconds:F1} s");

        using var categories = await JsonAsync(client, "/api/v1/catalog/categories?locale=fa");
        var category = categories.RootElement.EnumerateArray()
            .Select(c => c.GetProperty("slug").GetString()!)
            .First();
        using var listing = await JsonAsync(client, $"/api/v1/catalog/browse?c={Uri.EscapeDataString(category)}&locale=fa");
        var numbers = listing.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("number").GetInt64()).Take(4).ToList();
        var brand = listing.RootElement.GetProperty("facets").GetProperty("brands").EnumerateArray().Select(b => b.GetProperty("value").GetString()).FirstOrDefault();
        var c = Uri.EscapeDataString(category);
        using var parts = await JsonAsync(client, "/api/v1/catalog/sitemap");
        var pages = parts.RootElement.GetProperty("productPages").GetInt32();
        using (var scope = factory.Services.CreateScope())
        {
            var perPage = scope.ServiceProvider.GetRequiredService<SitemapService>().ProductsPerPage;
            output.WriteLine($"Product sitemaps: {pages} of up to {perPage} products");
            var published = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Products.CountAsync(p => p.IsPublished);
            Assert.Equal((published + perPage - 1) / perPage, pages);
            using var last = await JsonAsync(client, $"/api/v1/catalog/sitemap/Products?page={pages}");
            Assert.InRange(last.RootElement.GetArrayLength(), 1, perPage);
        }
        var feeds = factory.Services.GetRequiredService<FeedItemCache>();

        (string Name, Func<Task<HttpResponseMessage>> Call, double LimitMs)[] reads =
        [
            ("categories", () => client.GetAsync("/api/v1/catalog/categories?locale=fa"), 1000),
            ("home: newest", () => client.GetAsync("/api/v1/catalog/products?list=Newest&locale=fa&take=12"), 1000),
            ("home: discounted", () => client.GetAsync("/api/v1/catalog/products?list=Discounted&locale=fa&take=12"), 1000),
            ("category listing", () => client.GetAsync($"/api/v1/catalog/browse?c={c}&locale=fa"), 3000),
            ("category, brand + in stock", () => client.GetAsync($"/api/v1/catalog/browse?c={c}&brand={Uri.EscapeDataString(brand ?? "")}&stock=1&locale=fa"), 3000),
            ("category, cheapest, page 20", () => client.GetAsync($"/api/v1/catalog/browse?c={c}&sort=price_asc&page=20&locale=fa"), 3000),
            ("all products (search page)", () => client.GetAsync("/api/v1/catalog/browse?locale=fa"), 3000),
            ("text search", () => client.GetAsync($"/api/v1/catalog/browse?q={Uri.EscapeDataString("گوشی")}&locale=fa"), 3000),
            ("search without results", () => client.GetAsync($"/api/v1/catalog/browse?q={Uri.EscapeDataString("qzxwvk")}&locale=fa"), 3000),
            ("suggestions", () => client.GetAsync($"/api/v1/catalog/suggest?q={Uri.EscapeDataString("گوش")}&locale=fa"), 1000),
            ("product page", () => client.GetAsync($"/api/v1/catalog/products/{numbers[0]}?locale=fa"), 1000),
            ("compare 4", () => client.GetAsync($"/api/v1/catalog/compare?numbers={string.Join(',', numbers)}&locale=fa"), 1000),
            ("sitemap: parts", () => client.GetAsync("/api/v1/catalog/sitemap"), 1000),
            ("sitemap: products, page 1", () => client.GetAsync("/api/v1/catalog/sitemap/Products"), 10000),
            ("sitemap: products, last page", () => client.GetAsync($"/api/v1/catalog/sitemap/Products?page={pages}"), 10000),
            ("feed: Google (fa, IRR), cached", () => client.GetAsync("/api/v1/feeds/google/fa/IRR.xml"), 15000),
            // What a rebuild costs every FeedItemCache.Lifetime.
            ("feed: Google, rebuilt", () =>
            {
                feeds.Clear();
                return client.GetAsync("/api/v1/feeds/google/fa/IRR.xml");
            }, 15000),
        ];

        var report = new StringBuilder($"{"read",-30} {"median ms",10} {"max ms",8} {"KB",8}\n");
        var slow = new List<string>();
        foreach (var (name, call, limit) in reads)
        {
            using (var warm = await call())
                Assert.True(warm.StatusCode == HttpStatusCode.OK, $"{name}: {warm.StatusCode}");
            var times = new List<double>();
            long bytes = 0;
            for (var i = 0; i < Calls; i++)
            {
                var watch = Stopwatch.StartNew();
                using var response = await call();
                bytes = (await response.Content.ReadAsByteArrayAsync()).LongLength;
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            var median = times[Calls / 2];
            report.Append(CultureInfo.InvariantCulture, $"{name,-30} {median,10:F0} {times[^1],8:F0} {bytes / 1024,8}\n");
            if (median > limit)
                slow.Add($"{name}: {median:F0} ms (limit {limit} ms)");
        }
        output.WriteLine(report.ToString());
        Assert.Empty(slow);
    }

    /// <summary>
    /// Clones the published demo products (with translations, specs, images and variants) until the catalogue has
    /// <paramref name="target"/> products. Test data only: stock is copied as the demo seeder writes it.
    /// </summary>
    private async Task<int> CloneAsync(int target)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        var count = await db.Products.CountAsync();
        if (count >= target)
            return count;
        // The demo products only (a kept database may already hold copies, whose codes end in "-L{number}").
        var demoIds = (await db.Products.Where(p => p.SKU.StartsWith("DEMO-")).Select(p => new { p.Id, p.SKU }).ToListAsync())
            .Where(p => !Regex.IsMatch(p.SKU, @"-L\d+$"))
            .Select(p => p.Id)
            .ToList();
        var sources = await db.Products.AsNoTracking()
            .Where(p => demoIds.Contains(p.Id))
            .Include(p => p.SpecValues)
            .Include(p => p.Images)
            .Include(p => p.Variants)
            .AsSplitQuery()
            .ToListAsync();
        var next = await db.Products.IgnoreQueryFilters().MaxAsync(p => p.PublicNumber) + 1;
        for (var round = count / sources.Count; count < target; round++)
        {
            foreach (var source in sources)
            {
                if (count >= target)
                    break;
                db.Products.Add(Clone(source, round, next++));
                count++;
                if (count % 1000 == 0)
                {
                    await db.SaveChangesAsync();
                    db.ChangeTracker.Clear();
                }
            }
        }
        await db.SaveChangesAsync();
        return count;
    }

    private static Product Clone(Product source, int round, long number)
    {
        var suffix = round.ToString(CultureInfo.InvariantCulture);
        // Codes must be unique: the product number is.
        var code = number.ToString(CultureInfo.InvariantCulture);
        // Prices vary between the copies so that sorting and the price range have work to do.
        var factor = 1 + (round % 9) / 10m;
        return new Product
        {
            Name = $"{source.Name} {suffix}",
            Description = source.Description,
            SKU = $"{source.SKU}-L{code}",
            PublicNumber = number,
            Slug = $"{source.Slug}-{suffix}",
            Mpn = source.Mpn,
            WeightGrams = source.WeightGrams,
            MetaTitle = source.MetaTitle,
            MetaDescription = source.MetaDescription,
            Tags = source.Tags,
            Price = Math.Round(source.Price * factor),
            CompareAtPrice = source.CompareAtPrice is { } old ? Math.Round(old * factor) : null,
            // Every fifth copy is sold out (a product with variants keeps the sum of its variants' stock).
            Stock = round % 5 == 0 && source.Variants.Count == 0 ? 0 : source.Stock,
            RatingAverage = source.RatingAverage,
            RatingCount = source.RatingCount,
            IsPublished = source.IsPublished,
            ProductGroupId = source.ProductGroupId,
            BrandId = source.BrandId,
            Translations = source.Translations.Select(t => new CatalogTranslation
            {
                Locale = t.Locale,
                Name = $"{t.Name} {suffix}",
                Slug = t.Slug is null ? null : $"{t.Slug}-{suffix}",
                Description = t.Description,
                MetaTitle = t.MetaTitle,
                MetaDescription = t.MetaDescription,
                Tags = t.Tags,
            }).ToList(),
            SpecValues = source.SpecValues.Select(v => new ProductSpecValue
            {
                SpecId = v.SpecId,
                NumberValue = v.NumberValue,
                BooleanValue = v.BooleanValue,
                TextValue = v.TextValue,
                OptionId = v.OptionId,
            }).ToList(),
            Images = source.Images.Select(i => new ProductImage
            {
                Url = i.Url,
                SortOrder = i.SortOrder,
                Width = i.Width,
                Height = i.Height,
                Alt = i.Alt,
                AltTranslations = i.AltTranslations.Select(a => new ImageAltTranslation { Locale = a.Locale, Alt = a.Alt }).ToList(),
            }).ToList(),
            Variants = source.Variants.Select(v => new ProductVariant
            {
                Sku = $"{v.Sku}-L{code}-{v.SortOrder}",
                Price = v.Price is { } price ? Math.Round(price * factor) : null,
                CompareAtPrice = v.CompareAtPrice is { } old ? Math.Round(old * factor) : null,
                Stock = v.Stock,
                SortOrder = v.SortOrder,
                Options = v.Options.Select(o => new VariantOption { SpecId = o.SpecId, OptionId = o.OptionId }).ToList(),
            }).ToList(),
        };
    }

    /// <summary>Works through the search queue the catalogue changes filled (the worker does this every few seconds).</summary>
    private async Task IndexAsync()
    {
        using var scope = factory.Services.CreateScope();
        var index = scope.ServiceProvider.GetRequiredService<SearchIndexService>();
        while (await index.ProcessOutboxAsync() > 0)
        {
        }
    }

    /// <summary>Fresh planner statistics, as autovacuum would collect soon after a big import.</summary>
    private async Task AnalyzeAsync()
    {
        using var scope = factory.Services.CreateScope();
        // Fresh statistics, as the database would have them after a while.
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlRawAsync(ApiFactory.Provider switch
            {
                DatabaseProvider.PostgreSql => "ANALYZE",
                DatabaseProvider.SqlServer => "EXEC sp_updatestats",
                _ => "SELECT 1", // MySQL: InnoDB keeps its statistics current itself (innodb_stats_auto_recalc).
            });
    }

    private static async Task<JsonDocument> JsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
    }
}
