using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Search;

namespace OnlineShop.Application.Search;

/// <summary>
/// Queues products for the external engine after a write that bypasses the change tracker (atomic updates of stock,
/// reservations, ratings and ended offers, which <c>SearchOutboxInterceptor</c> cannot see) changes what listing
/// filters and sorts read (<see cref="ListingFacts"/>). Their search texts are unchanged, so only the engine's copy is
/// rewritten. Does nothing when the database searches.
/// </summary>
public sealed class SearchEngineRefresh(IApplicationDbContext db, TimeProvider clock, IOptions<SearchOptions> options)
{
    /// <summary>Adds the entries to the change tracker; the caller's next save stores them.</summary>
    /// <returns>Whether anything was added.</returns>
    public bool Add(IEnumerable<Guid> productIds)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        if (!options.Value.UsesEngine)
            return false;
        var now = clock.GetUtcNow().UtcDateTime;
        var added = false;
        foreach (var id in productIds.Distinct())
        {
            db.SearchEngineOutbox.Add(new SearchEngineOutboxEntry { ProductId = id, EnqueuedUtc = now });
            added = true;
        }
        return added;
    }

    /// <summary>Adds the entries and saves them at once.</summary>
    public async Task SaveAsync(IEnumerable<Guid> productIds, CancellationToken cancellationToken = default)
    {
        if (Add(productIds))
            await db.SaveChangesAsync(cancellationToken);
    }
}
