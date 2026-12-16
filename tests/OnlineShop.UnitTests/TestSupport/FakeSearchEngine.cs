using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Search;
using OnlineShop.Domain.Search;

namespace OnlineShop.UnitTests.TestSupport;

/// <summary>
/// An external search engine in memory: indexes (documents and their listing facts), aliases, canned answers, a
/// listing counter, and a switch that makes it fail.
/// </summary>
public sealed class FakeSearchEngine : ISearchEngine
{
    private int _created;

    public Dictionary<string, Dictionary<Guid, SearchDocument>> Indexes { get; } = [];

    public Dictionary<string, string> Aliases { get; } = [];

    /// <summary>What <see cref="MatchAsync"/> answers.</summary>
    public Dictionary<Guid, double> Matches { get; } = [];

    public string? Similar { get; set; }

    /// <summary>The listing facts written with the documents, per index.</summary>
    public Dictionary<string, Dictionary<Guid, ListingFacts>> Facts { get; } = [];

    /// <summary>Indexes made before the listing facts (an older mapping), by alias.</summary>
    public HashSet<string> Outdated { get; } = [];

    /// <summary>What <see cref="CountAsync"/> answers (it fails without one).</summary>
    public Func<ListingRequest, ListingCounts>? Listing { get; set; }

    /// <summary>The listings it was asked to count.</summary>
    public List<ListingRequest> Counted { get; } = [];

    /// <summary>Every call fails while set.</summary>
    public bool Down { get; set; }

    public int Calls { get; private set; }

    public string AliasFor(string locale) => $"test-{locale}";

    /// <summary>The documents a language's alias points at.</summary>
    public Dictionary<Guid, SearchDocument> Live(string locale) => Indexes[Aliases[AliasFor(locale)]];

    /// <summary>The listing facts a language's alias points at.</summary>
    public Dictionary<Guid, ListingFacts> LiveFacts(string locale) => Facts[Aliases[AliasFor(locale)]];

    public Task<IReadOnlyDictionary<Guid, double>> MatchAsync(SearchTerms terms, string locale, int limit, CancellationToken cancellationToken = default)
    {
        Touch();
        return Task.FromResult<IReadOnlyDictionary<Guid, double>>(new Dictionary<Guid, double>(Matches));
    }

    public Task<string?> SimilarWordAsync(string word, string locale, CancellationToken cancellationToken = default)
    {
        Touch();
        return Task.FromResult(Similar);
    }

    public Task<bool> IndexCurrentAsync(string locale, CancellationToken cancellationToken = default)
    {
        Touch();
        return Task.FromResult(Aliases.TryGetValue(AliasFor(locale), out var index) && !Outdated.Contains(index));
    }

    public Task<ListingCounts> CountAsync(ListingRequest request, string locale, CancellationToken cancellationToken = default)
    {
        Touch();
        Counted.Add(request);
        return Task.FromResult(Listing?.Invoke(request) ?? throw new SearchEngineException("No listing answer is set."));
    }

    public Task<string> CreateIndexAsync(string locale, CancellationToken cancellationToken = default)
    {
        Touch();
        var name = $"{AliasFor(locale)}-{++_created}";
        Indexes[name] = [];
        Facts[name] = [];
        return Task.FromResult(name);
    }

    public Task WriteAsync(string index, IReadOnlyCollection<SearchDocument> upserts, IReadOnlyDictionary<Guid, ListingFacts> facts, IReadOnlyCollection<Guid> deletes, CancellationToken cancellationToken = default)
    {
        Touch();
        var name = Aliases.GetValueOrDefault(index) ?? index;
        var target = Indexes[name];
        var targetFacts = Facts[name];
        foreach (var d in upserts)
        {
            target[d.ProductId] = d;
            if (facts.TryGetValue(d.ProductId, out var f))
                targetFacts[d.ProductId] = f;
            else
                targetFacts.Remove(d.ProductId);
        }
        foreach (var id in deletes)
        {
            target.Remove(id);
            targetFacts.Remove(id);
        }
        return Task.CompletedTask;
    }

    public Task PublishAsync(string locale, string index, CancellationToken cancellationToken = default)
    {
        Touch();
        var alias = AliasFor(locale);
        foreach (var old in Indexes.Keys.Where(k => k.StartsWith(alias + "-", StringComparison.Ordinal) && k != index).ToList())
        {
            Indexes.Remove(old);
            Facts.Remove(old);
        }
        Aliases[alias] = index;
        return Task.CompletedTask;
    }

    private void Touch()
    {
        Calls++;
        if (Down)
            throw new SearchEngineException("The fake engine is down.");
    }
}
