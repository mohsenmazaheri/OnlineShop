using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Common;
using OnlineShop.Application.Search;

namespace OnlineShop.UnitTests.TestSupport;

/// <summary>Search pieces as the services get them in a shop that searches in its database (no external engine).</summary>
public static class TestSearch
{
    private sealed class NoListing : IListingEngine
    {
        public Task<ListingCounts?> TryCountAsync(ListingRequest request, string locale, CancellationToken cancellationToken = default) =>
            Task.FromResult<ListingCounts?>(null);
    }

    /// <summary>A listing engine that never answers: the database counts.</summary>
    public static IListingEngine NoListingEngine { get; } = new NoListing();

    /// <summary>The engine refresh without an engine (adds nothing), or with the given search options.</summary>
    public static SearchEngineRefresh Refresh(IApplicationDbContext db, TimeProvider? clock = null, SearchOptions? search = null) =>
        new(db, clock ?? TimeProvider.System, Options.Create(search ?? new SearchOptions()));

    /// <summary>The listing service with the database's text search and counting (or the given ones).</summary>
    public static ProductBrowseService Browse(IApplicationDbContext db, StoreOptions store, TimeProvider clock, ProductTextSearch? text = null, IListingEngine? engine = null) =>
        new(db, new ProductQueries(db), text ?? new ProductTextSearch(db, new SimpleProductSearch(db)), new SearchTermLog(db, clock), new MemoryListing(db), engine ?? NoListingEngine, Options.Create(store));
}
