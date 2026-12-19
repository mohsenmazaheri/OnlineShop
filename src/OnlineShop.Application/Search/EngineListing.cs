using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog.Browse;

namespace OnlineShop.Application.Search;

/// <summary>
/// Counts listings with the external engine's aggregations while it may answer (configured, built, not behind, no
/// recent failure). A failure marks the engine down for <c>Search:Engine:RetrySeconds</c> and answers null, so the
/// database counts that listing and the next ones. Pages beyond the engine's result window
/// (<see cref="MaxWindow"/>) are counted by the database too.
/// </summary>
public sealed partial class EngineListing(
    ISearchEngine engine,
    SearchEngineHealth health,
    TimeProvider clock,
    IOptions<SearchOptions> options,
    ILogger<EngineListing> logger) : IListingEngine
{
    /// <summary>The engines' default index.max_result_window: no page may end beyond it.</summary>
    public const int MaxWindow = 10_000;

    /// <summary>
    /// Counts in the engine while it can serve and the page lies within its result window; null hands the listing to the
    /// database (also when the engine fails now).
    /// </summary>
    public async Task<ListingCounts?> TryCountAsync(ListingRequest request, string locale, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.GetUtcNow().UtcDateTime;
        if (!options.Value.UsesEngine || !health.CanServe(now))
            return null;
        if (!request.ByScore && request.Skip + request.Take > MaxWindow)
            return null;
        try
        {
            var counts = await engine.CountAsync(request, locale, cancellationToken);
            if (health.Recover())
                LogBack(logger);
            return counts;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            if (health.Fail(now, TimeSpan.FromSeconds(options.Value.Engine.RetrySeconds)))
                LogDown(logger, options.Value.Engine.RetrySeconds, ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Counting a listing in the search engine failed; the database counts listings, the engine is tried again in {Seconds} s.")]
    private static partial void LogDown(ILogger logger, int seconds, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "The search engine counts listings again.")]
    private static partial void LogBack(ILogger logger);
}
