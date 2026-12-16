using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Catalog.Reviews;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Search;
using OnlineShop.Domain.Search;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class MemoryListingTests : DemoCatalogTestBase
{
    private static ListingRequest Request(IReadOnlyList<ListingFilter>? filters = null, BrowseSort sort = BrowseSort.Newest, IReadOnlyCollection<Guid>? found = null, int skip = 0, int take = 24) =>
        new(null, null, null, found, filters ?? [], sort, skip, take);

    private static Task<ListingCounts> CountAsync(AppDbContext db, ListingRequest request) =>
        new MemoryListing(db).CountAsync(db.Products.AsNoTracking().Where(p => p.IsPublished), request);

    [Fact]
    public async Task Counts_pages_and_leaves_each_filter_out_of_its_own_facet()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var published = await db.Products.CountAsync(p => p.IsPublished);
        var orvia = await db.Brands.Where(b => b.Slug == "orvia").Select(b => b.Id).SingleAsync();

        var all = await CountAsync(db, Request(take: 5));
        Assert.Equal(published, all.Total);
        Assert.Equal(5, all.Page.Count);
        Assert.Contains(orvia, all.Present.Brands);
        Assert.Empty(all.WithoutFilter);

        var filtered = await CountAsync(db, Request([new BrandFilter([orvia]), new StockFilter()]));
        Assert.Equal(all.Brands.Count, filtered.Brands.Count);
        Assert.True(filtered.Total < published);
        Assert.Equal(filtered.Total, filtered.SubCategories.Values.Sum());
        // The scope is unchanged by filters.
        Assert.Equal(all.Present, filtered.Present, new PresenceComparer());

        var none = await CountAsync(db, Request([new BrandFilter([]), new StockFilter()]));
        Assert.Equal(0, none.Total);
        // Without the brand filter the available products would show; without the stock filter still none.
        Assert.Equal([("brand", all.InStock), ("stock", 0)], none.WithoutFilter.Select(f => (f.Key, f.Value)));
    }

    [Fact]
    public async Task By_score_every_match_comes_back_available_first()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var found = await db.Products.Where(p => p.IsPublished).OrderBy(p => p.PublicNumber).Select(p => p.Id).Take(30).ToListAsync();
        var available = await db.Products.Where(p => found.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Stock - p.Reserved > 0);

        var counts = await CountAsync(db, Request(sort: BrowseSort.Relevance, found: found, skip: 24, take: 24));

        Assert.Equal(found.Count, counts.Page.Count);
        Assert.Equal(counts.Page.OrderByDescending(id => available[id]), counts.Page);
    }

    private sealed class PresenceComparer : IEqualityComparer<ListingPresence>
    {
        public bool Equals(ListingPresence? x, ListingPresence? y) =>
            x!.Groups.SetEquals(y!.Groups) && x.Brands.SetEquals(y.Brands) && x.Options.SetEquals(y.Options) && x.Specs.SetEquals(y.Specs);

        public int GetHashCode(ListingPresence obj) => obj.Groups.Count;
    }
}

public sealed class ListingFactsTests : DemoCatalogTestBase
{
    [Fact]
    public async Task Facts_hold_what_listings_filter_on_including_variant_options()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var hoodie = await db.Products.Where(p => p.SKU == "DEMO-FSH-003").Select(p => new { p.Id, p.PublicNumber, p.BrandId, p.ProductGroupId, Available = p.Stock - p.Reserved > 0 }).SingleAsync();
        var variantOptions = await db.ProductVariants.Where(v => v.ProductId == hoodie.Id).SelectMany(v => v.Options).Select(o => o.OptionId).Distinct().ToListAsync();
        var offer = await db.Products.Where(p => p.IsPublished && p.CompareAtPrice > p.Price).Select(p => new { p.Id, p.Price, CompareAt = p.CompareAtPrice!.Value }).FirstAsync();
        var hidden = await db.Products.FirstAsync(p => p.IsPublished && p.Id != hoodie.Id && p.Id != offer.Id);
        hidden.IsPublished = false;
        await db.SaveChangesAsync();

        var facts = await ListingFacts.LoadAsync(db, [hoodie.Id, offer.Id, hidden.Id, Guid.NewGuid()]);

        Assert.Equal(2, facts.Count);
        var hoodieFacts = facts[hoodie.Id];
        Assert.Equal((hoodie.PublicNumber, hoodie.BrandId, hoodie.ProductGroupId, hoodie.Available), (hoodieFacts.Number, hoodieFacts.BrandId, hoodieFacts.GroupId, hoodieFacts.Available));
        Assert.NotEmpty(variantOptions);
        Assert.All(variantOptions, o => Assert.Contains(o, hoodieFacts.Options));
        Assert.Equal(hoodieFacts.Options.Count, hoodieFacts.Options.Distinct().Count());
        Assert.NotEmpty(hoodieFacts.Specs);
        var sale = facts[offer.Id];
        Assert.True(sale.OnSale);
        Assert.Equal((offer.CompareAt - offer.Price) / offer.CompareAt, sale.Discount);
        Assert.Equal(0, (sale with { CompareAt = null }).Discount);
        Assert.Empty(await ListingFacts.LoadAsync(db, []));
    }
}

public sealed class SearchEngineRefreshTests : DemoCatalogTestBase
{
    private static readonly SearchOptions Engine = new() { Provider = SearchProvider.OpenSearch, Engine = { Url = "http://search:9200" } };

    [Fact]
    public async Task Products_are_queued_for_the_engine_only_when_one_is_used()
    {
        await using var db = Database.CreateContext();
        var id = Guid.NewGuid();

        Assert.False(TestSearch.Refresh(db, Database.Clock).Add([id]));
        await TestSearch.Refresh(db, Database.Clock).SaveAsync([id]);
        Assert.Equal(0, await db.SearchEngineOutbox.CountAsync());

        await TestSearch.Refresh(db, Database.Clock, Engine).SaveAsync([id, id, Guid.NewGuid()]);
        Assert.Equal(2, await db.SearchEngineOutbox.CountAsync());
        Assert.Equal(Database.Clock.GetUtcNow().UtcDateTime, (await db.SearchEngineOutbox.FirstAsync(e => e.ProductId == id)).EnqueuedUtc);
        Assert.False(TestSearch.Refresh(db, Database.Clock, Engine).Add([]));
    }

    [Fact]
    public async Task Stock_reservations_ended_offers_and_ratings_reach_the_engine()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        await db.SearchEngineOutbox.ExecuteDeleteAsync();
        async Task<List<Guid>> TakeQueuedAsync()
        {
            var queued = await db.SearchEngineOutbox.Select(e => e.ProductId).ToListAsync();
            await db.SearchEngineOutbox.ExecuteDeleteAsync();
            db.ChangeTracker.Clear();
            return queued;
        }

        var item = (await StockItemLookup.FindAsync(db, "DEMO-FSH-001")).Value;
        var ledger = TestLedger.For(db, Store, search: Engine);
        var stock = await db.Products.Where(p => p.Id == item.ProductId).Select(p => p.Stock).SingleAsync();
        Assert.True((await ledger.SetTotalAsync(item, stock + 3, "count")).IsSuccess);
        Assert.Equal([item.ProductId], await TakeQueuedAsync());

        var reservations = new StockReservationService(db, ledger, TestSearch.Refresh(db, Database.Clock, Engine), Database.Clock,
            Options.Create(new InventoryOptions()), Options.Create(Store));
        Assert.True((await reservations.ReserveAsync("order:1", [new(item, 2)])).IsSuccess);
        Assert.Equal([item.ProductId], await TakeQueuedAsync());
        Assert.Equal(1, await reservations.ReleaseAsync("order:1"));
        Assert.Equal([item.ProductId], await TakeQueuedAsync());

        var product = await db.Products.SingleAsync(p => p.Id == item.ProductId);
        product.CompareAtPrice = product.Price + 10;
        product.SaleEndsUtc = Database.Clock.GetUtcNow().UtcDateTime.AddMinutes(1);
        await db.SaveChangesAsync();
        await TakeQueuedAsync();
        Database.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await new SaleExpiryService(db, TestSearch.Refresh(db, Database.Clock, Engine), Database.Clock).EndExpiredAsync());
        Assert.Equal([item.ProductId], await TakeQueuedAsync());

        await ReviewService.UpdateRatingAsync(db, TestSearch.Refresh(db, Database.Clock, Engine), item.ProductId);
        Assert.Equal([item.ProductId], await TakeQueuedAsync());
    }
}

public sealed class EngineListingTests
{
    private static readonly SearchOptions Engine = new() { Provider = SearchProvider.OpenSearch, Engine = { Url = "http://search:9200", RetrySeconds = 30 } };
    private readonly FakeSearchEngine _engine = new();
    private readonly SearchEngineHealth _health = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));

    private static readonly ListingCounts Empty = new(0, [], new ListingPresence(new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()),
        new Dictionary<Guid, int>(), new Dictionary<Guid, int>(), new Dictionary<Guid, int>(), null, 0, 0, new Dictionary<Guid, int>(), new Dictionary<Guid, ValueSpan>(), new Dictionary<Guid, int>(), []);

    private EngineListing Listing(SearchOptions? options = null) => new(_engine, _health, _clock, Options.Create(options ?? Engine), NullLogger<EngineListing>.Instance);

    private static ListingRequest Request(int skip = 0, IReadOnlyCollection<Guid>? found = null) => new(null, null, null, found, [], found is null ? BrowseSort.Newest : BrowseSort.Relevance, skip, 24);

    [Fact]
    public async Task The_engine_counts_only_while_it_may_serve()
    {
        _engine.Listing = _ => Empty;
        Assert.Null(await Listing(new SearchOptions()).TryCountAsync(Request(), "en"));
        Assert.Null(await Listing().TryCountAsync(Request(), "en"));
        Assert.Empty(_engine.Counted);

        _health.SetReady(true);
        Assert.Same(Empty, await Listing().TryCountAsync(Request(), "en"));
        // Pages past the engine's result window are counted by the database; every match by score is fine.
        Assert.Null(await Listing().TryCountAsync(Request(skip: EngineListing.MaxWindow), "en"));
        Assert.Same(Empty, await Listing().TryCountAsync(Request(skip: EngineListing.MaxWindow, found: [Guid.NewGuid()]), "en"));
        Assert.Equal(2, _engine.Counted.Count);
    }

    [Fact]
    public async Task A_failure_hands_listings_to_the_database_for_a_while()
    {
        _health.SetReady(true);
        _engine.Listing = null;

        Assert.Null(await Listing().TryCountAsync(Request(), "en"));
        Assert.False(_health.CanServe(_clock.GetUtcNow().UtcDateTime));
        _engine.Listing = _ => Empty;
        Assert.Null(await Listing().TryCountAsync(Request(), "en"));
        Assert.Single(_engine.Counted);

        _clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Same(Empty, await Listing().TryCountAsync(Request(), "en"));
        Assert.True(_health.CanServe(_clock.GetUtcNow().UtcDateTime));
    }
}

public sealed class ProductBrowseEngineTests : DemoCatalogTestBase
{
    private sealed class CannedListing(Func<ListingRequest, ListingCounts?> answer) : IListingEngine
    {
        public List<ListingRequest> Requests { get; } = [];

        public Task<ListingCounts?> TryCountAsync(ListingRequest request, string locale, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    [Fact]
    public async Task The_engine_s_counts_are_labelled_from_the_database_and_its_page_order_is_kept()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var orvia = await db.Brands.Where(b => b.Slug == "orvia").Select(b => b.Id).SingleAsync();
        var color = await db.ProductSpecs.Where(s => s.Code == "color").Select(s => s.Id).SingleAsync();
        var colours = await db.SpecOptions.Where(o => o.SpecId == color).OrderBy(o => o.SortOrder).Select(o => new { o.Id, o.Code }).ToListAsync();
        var page = await db.Products.Where(p => p.IsPublished).OrderBy(p => p.PublicNumber).Select(p => p.Id).Take(2).ToListAsync();
        var listing = new CannedListing(request => new ListingCounts(
            7,
            page,
            new ListingPresence(new HashSet<Guid>(), new HashSet<Guid> { orvia }, colours.Select(c => c.Id).ToHashSet(), new HashSet<Guid> { color }),
            new Dictionary<Guid, int>(),
            new Dictionary<Guid, int>(),
            new Dictionary<Guid, int> { [orvia] = 7 },
            new ValueSpan(10.00m, 20.00m),
            5,
            1,
            new Dictionary<Guid, int> { [colours[0].Id] = 3 },
            new Dictionary<Guid, ValueSpan>(),
            new Dictionary<Guid, int>(),
            []));

        var result = (await TestSearch.Browse(db, Store, Database.Clock, engine: listing)
            .BrowseAsync(new BrowseQuery { Brands = ["orvia"], Options = new Dictionary<string, IReadOnlyList<string>> { ["color"] = [colours[1].Code, "nope"] }, Page = 2 }, "en")).Value;

        var request = Assert.Single(listing.Requests);
        Assert.Equal((24, 24), (request.Skip, request.Take));
        Assert.Equal([orvia], Assert.IsType<BrandFilter>(request.Filters[0]).Ids.ToList());
        var option = Assert.IsType<OptionFilter>(request.Filters[1]);
        Assert.Equal(color, option.Spec);
        Assert.Equal([colours[1].Id], option.Chosen.ToList());
        Assert.Equal(colours.Count, option.All.Count);

        Assert.Equal(7, result.Total);
        Assert.Equal(await new ProductQueries(db).CardsAsync(page, "en"), result.Items);
        Assert.Equal(("Orvia", 7, true), (result.Facets.Brands.Single().Label, result.Facets.Brands.Single().Count, result.Facets.Brands.Single().Selected));
        Assert.Equal((10.00m, 20.00m, 5, 1), (result.Facets.Price!.Min, result.Facets.Price.Max, result.Facets.InStock, result.Facets.Discounted));
        var facet = result.Facets.Specs.Single(s => s.Code == "color");
        Assert.Equal(colours.Select(c => c.Code), facet.Options.Select(o => o.Value));
        Assert.Equal(3, facet.Options[0].Count);
        Assert.True(facet.Options[1].Selected);
    }

    [Fact]
    public async Task A_spec_filter_the_scope_lacks_is_dropped_and_the_engine_asked_again()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var memory = new MemoryListing(db);
        var listing = new CannedListing(request => request.Filters.Count == 0 ? null : new ListingCounts(0, [],
            new ListingPresence(new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()),
            new Dictionary<Guid, int>(), new Dictionary<Guid, int>(), new Dictionary<Guid, int>(), null, 0, 0,
            new Dictionary<Guid, int>(), new Dictionary<Guid, ValueSpan>(), new Dictionary<Guid, int>(), [KeyValuePair.Create(request.Filters[0].Key, 3)]));

        var result = (await TestSearch.Browse(db, Store, Database.Clock, engine: listing)
            .BrowseAsync(new BrowseQuery { Flags = ["no-such"], Options = new Dictionary<string, IReadOnlyList<string>> { ["color"] = ["black"] } }, "en")).Value;

        // The first answer had no colour in its scope: asked again without the filter (here the database answered).
        Assert.Equal(2, listing.Requests.Count);
        Assert.Empty(listing.Requests[1].Filters);
        Assert.Equal(await db.Products.CountAsync(p => p.IsPublished), result.Total);
        Assert.Empty(result.Relaxations);
    }
}
