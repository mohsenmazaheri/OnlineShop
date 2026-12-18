namespace OnlineShop.Application.Catalog.Browse;

/// <summary>
/// One filter of a listing, resolved to ids. <see cref="Key"/> names it so a facet can leave its own filter out:
/// brand, group, price, stock, sale, o:{spec}, n:{spec}, y:{spec}.
/// </summary>
public abstract record ListingFilter
{
    public abstract string Key { get; }

    /// <summary>The spec this filter is about (null for brand, group, price, stock and sale).</summary>
    public virtual Guid? SpecId => null;
}

/// <summary>Products of any of these brands (none: nothing matches, as for an unknown brand address).</summary>
public sealed record BrandFilter(IReadOnlyCollection<Guid> Ids) : ListingFilter
{
    public override string Key => "brand";
}

public sealed record GroupFilter(IReadOnlyCollection<Guid> Ids) : ListingFilter
{
    public override string Key => "group";
}

/// <summary>A price range in the base currency (both ends included).</summary>
public sealed record PriceFilter(decimal? Min, decimal? Max) : ListingFilter
{
    public override string Key => "price";
}

/// <summary>Available (stock − reserved &gt; 0).</summary>
public sealed record StockFilter : ListingFilter
{
    public override string Key => "stock";
}

/// <summary>Has an old price above the price.</summary>
public sealed record SaleFilter : ListingFilter
{
    public override string Key => "sale";
}

/// <summary>Has any of the chosen options of an Option spec (its own value or a variant's).</summary>
/// <param name="Chosen">The chosen options (none: nothing matches, as for unknown option codes).</param>
/// <param name="All">Every option of the spec, counted by its facet.</param>
public sealed record OptionFilter(Guid Spec, IReadOnlyCollection<Guid> Chosen, IReadOnlyCollection<Guid> All) : ListingFilter
{
    public override string Key => $"o:{Spec}";

    public override Guid? SpecId => Spec;
}

/// <summary>Has a value of a Number spec within the range.</summary>
public sealed record NumberFilter(Guid Spec, NumberRange Range) : ListingFilter
{
    public override string Key => $"n:{Spec}";

    public override Guid? SpecId => Spec;
}

/// <summary>Has "yes" for a Boolean spec.</summary>
public sealed record YesFilter(Guid Spec) : ListingFilter
{
    public override string Key => $"y:{Spec}";

    public override Guid? SpecId => Spec;
}

/// <summary>
/// What to count and which page to return: the scope (a category, sub-category or brand; the products a text search
/// found), the filters, the order and the page. With <see cref="Found"/> and <see cref="BrowseSort.Relevance"/> every
/// matching product comes back (the caller orders them by score).
/// </summary>
public sealed record ListingRequest(
    Guid? CategoryId,
    Guid? SubCategoryId,
    Guid? BrandId,
    IReadOnlyCollection<Guid>? Found,
    IReadOnlyList<ListingFilter> Filters,
    BrowseSort Sort,
    int Skip,
    int Take)
{
    /// <summary>Every match is wanted, to be ordered by its search score.</summary>
    public bool ByScore => Found is not null && Sort == BrowseSort.Relevance;
}

/// <summary>The smallest and largest value of a number among products.</summary>
public sealed record ValueSpan(decimal Min, decimal Max);

/// <summary>
/// What a listing's filters leave: the total, the page's product ids in order, and every count its facets show. A facet
/// counts with every filter applied except its own ("disjunctive"). <see cref="Present"/> is what the scope holds
/// without filters (a facet lists those values, with 0 where the filters leave none).
/// </summary>
/// <param name="SubCategories">Matching products per sub-category.</param>
/// <param name="Options">Per option: products with it, counted for its spec's facet.</param>
/// <param name="Numbers">Per Number spec: the span of values, counted for its facet.</param>
/// <param name="Yes">Per Boolean spec: products with "yes", counted for its facet.</param>
/// <param name="WithoutFilter">Per filter key, in the filters' order: products matching every other filter.</param>
public sealed record ListingCounts(
    int Total,
    IReadOnlyList<Guid> Page,
    ListingPresence Present,
    IReadOnlyDictionary<Guid, int> SubCategories,
    IReadOnlyDictionary<Guid, int> Groups,
    IReadOnlyDictionary<Guid, int> Brands,
    ValueSpan? Price,
    int InStock,
    int Discounted,
    IReadOnlyDictionary<Guid, int> Options,
    IReadOnlyDictionary<Guid, ValueSpan> Numbers,
    IReadOnlyDictionary<Guid, int> Yes,
    IReadOnlyList<KeyValuePair<string, int>> WithoutFilter);

/// <summary>The groups, brands, options and specs (with any value) of a listing's scope, before filters.</summary>
public sealed record ListingPresence(
    IReadOnlySet<Guid> Groups,
    IReadOnlySet<Guid> Brands,
    IReadOnlySet<Guid> Options,
    IReadOnlySet<Guid> Specs);

/// <summary>
/// Counts a listing in the external search engine when it may answer (null: the database counts instead, as when the
/// shop searches in the database, the engine is not ready or behind, or it just failed).
/// </summary>
public interface IListingEngine
{
    /// <summary>The listing's counts from the engine, or null when the database must count it.</summary>
    Task<ListingCounts?> TryCountAsync(ListingRequest request, string locale, CancellationToken cancellationToken = default);
}
