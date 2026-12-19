using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Search;
using OnlineShop.Domain.Catalog;

namespace OnlineShop.Application.Catalog.Browse;

/// <summary>Product listings with filters and facets: category, sub-category and brand pages, and search results.</summary>
public interface IProductBrowse
{
    /// <summary>
    /// One page of a listing with its facets: filters resolved to ids (unknown ones match nothing), counted by the engine
    /// or in memory with the same answer.
    /// </summary>
    Task<Result<BrowseResult>> BrowseAsync(BrowseQuery query, string? locale, CancellationToken cancellationToken = default);
}

/// <summary>
/// Lists the published products of a scope (a category, a sub-category, a brand, a text search, or everything) with
/// filters and facet counts. The address's filters are resolved to ids here; the counting, ordering and paging is done
/// by the external search engine's aggregations when it may answer (<see cref="IListingEngine"/>), else in memory over
/// database rows (<see cref="MemoryListing"/>): both give the same answers. Facet counts are "disjunctive": each facet
/// counts with every other filter applied but not its own, so choosing a brand still shows how many each other brand
/// has. Names, labels and the cards (price and stock as shown) always come from the database. Available stock
/// (stock − reserved) decides "in stock"; prices are in the base currency.
/// </summary>
public sealed class ProductBrowseService(
    IApplicationDbContext db,
    IProductQueries cards,
    ProductTextSearch textSearch,
    SearchTermLog searchLog,
    MemoryListing memory,
    IListingEngine engine,
    IOptions<StoreOptions> store) : IProductBrowse
{
    public const int PageSize = 24;
    public const string NotFoundCode = "browse.not_found";

    private sealed record SpecInfo(Guid Id, string Code, SpecKind Kind, int SortOrder, string Name, string? Group, string? Unit);

    private sealed record OptionInfo(Guid Id, Guid SpecId, string Code, string Label, int SortOrder);

    private sealed record Scoped(BrowseScope Scope, IQueryable<Product> Products, Guid? CategoryId, Guid? SubCategoryId, Guid? BrandId);

    public async Task<Result<BrowseResult>> BrowseAsync(BrowseQuery query, string? locale, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var language = store.Value.ContentLocale(locale);
        var products = db.Products.AsNoTracking().Where(p => p.IsPublished);

        var scoped = await ScopeAsync(query, language, products, cancellationToken);
        if (!scoped.IsSuccess)
            return scoped.Error!;
        var (scope, inScope, categoryId, subCategoryId, brandId) = scoped.Value;

        // A text search narrows the scope to what it found (at most ProductTextSearch.MaxResults).
        IReadOnlyDictionary<Guid, double>? scores = null;
        TextSearchOutcome? search = null;
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            search = await textSearch.SearchAsync(query.Text, language, cancellationToken);
            scores = search.Scores;
            var found = scores.Keys.ToList();
            inScope = inScope.Where(p => found.Contains(p.Id));
        }

        var brandIds = await BrandIdsAsync(query.Brands, cancellationToken);
        var filters = await FiltersAsync(query, brandIds, cancellationToken);
        var sort = query.Sort ?? (scores is null ? BrowseSort.Newest : BrowseSort.Relevance);
        var request = new ListingRequest(categoryId, subCategoryId, brandId, scores?.Keys.ToList(), filters, sort, (query.Page - 1) * PageSize, PageSize);
        var counts = await CountAsync(request, inScope, language, cancellationToken);
        // A filter on a spec the scope has no values of is ignored, as if it were not in the address.
        if (filters.Any(f => f.SpecId is { } spec && !counts.Present.Specs.Contains(spec)))
        {
            request = request with { Filters = filters.Where(f => f.SpecId is not { } spec || counts.Present.Specs.Contains(spec)).ToList() };
            counts = await CountAsync(request, inScope, language, cancellationToken);
        }

        var specs = await SpecsAsync(counts.Present.Specs, language, cancellationToken);
        var specOptions = await OptionsAsync(specs.Keys.ToHashSet(), language, cancellationToken);
        var chosenOptions = request.Filters.OfType<OptionFilter>().ToDictionary(f => f.Spec, f => f.Chosen.ToHashSet());
        var chosenRanges = request.Filters.OfType<NumberFilter>().ToDictionary(f => f.Spec, f => f.Range);
        var chosenFlags = request.Filters.OfType<YesFilter>().Select(f => f.Spec).ToHashSet();
        var facets = new BrowseFacets(
            await SubCategoryFacetAsync(categoryId, query.SubCategory is null ? scope : null, counts.SubCategories, language, cancellationToken),
            await GroupFacetAsync(counts.Groups, counts.Present.Groups, query.Groups, language, cancellationToken),
            await BrandFacetAsync(counts.Brands, counts.Present.Brands, brandIds, language, cancellationToken),
            counts.Price is { } price ? new PriceRange(price.Min, price.Max) : null,
            query.MinPrice,
            query.MaxPrice,
            counts.InStock,
            query.InStock,
            counts.Discounted,
            query.Discounted,
            specs.Values.OrderBy(s => s.SortOrder).Select(spec => spec.Kind switch
            {
                SpecKind.Option => OptionFacet(spec, specOptions, counts.Present.Options, counts.Options, chosenOptions.GetValueOrDefault(spec.Id)),
                SpecKind.Number => NumberFacet(spec, counts.Numbers.GetValueOrDefault(spec.Id), chosenRanges.GetValueOrDefault(spec.Id)),
                _ => new SpecFacet(spec.Code, spec.Name, spec.Group, spec.Kind.ToString(), spec.Unit, [], null, null, null, null,
                    counts.Yes.GetValueOrDefault(spec.Id), chosenFlags.Contains(spec.Id)),
            }).ToList());

        // By score: every match came back (available first, then newest); a stable sort by score keeps that for ties.
        var page = request.ByScore
            ? counts.Page.OrderByDescending(id => scores!.GetValueOrDefault(id)).Skip(request.Skip).Take(request.Take).ToList()
            : counts.Page;
        var items = await cards.CardsAsync(page, language, cancellationToken);
        // With nothing found under several filters, how many each filter alone is hiding ("remove this filter: 12").
        var relaxations = counts.Total == 0
            ? counts.WithoutFilter.Select(f => new Relaxation(FilterName(f.Key, specs), f.Value)).Where(x => x.Count > 0).OrderByDescending(x => x.Count).ToList()
            : [];
        if (search is not null && query.Page == 1 && !query.HasFilters)
            await searchLog.RecordAsync(language, query.Text!, counts.Total > 0, cancellationToken);
        var help = search is null ? null : new BrowseSearch(search.ExactNumber, search.CorrectedText, search.DidYouMean);
        return new BrowseResult(scope, items, counts.Total, query.Page, PageSize, sort, query.HasFilters, facets, help, relaxations);
    }

    /// <summary>The engine's counts when it may answer, else the database's.</summary>
    private async Task<ListingCounts> CountAsync(ListingRequest request, IQueryable<Product> inScope, string language, CancellationToken cancellationToken) =>
        await engine.TryCountAsync(request, language, cancellationToken) ?? await memory.CountAsync(inScope, request, cancellationToken);

    /// <summary>
    /// The address's filters as ids, in a fixed order (brand, group, price, stock, sale, then specs as written). Spec
    /// filters need a filterable spec of the right kind with that code; unknown option codes and brands match nothing.
    /// </summary>
    private async Task<List<ListingFilter>> FiltersAsync(BrowseQuery query, HashSet<Guid> brandIds, CancellationToken cancellationToken)
    {
        var filters = new List<ListingFilter>();
        if (query.Brands.Count > 0)
            filters.Add(new BrandFilter(brandIds));
        if (query.Groups.Count > 0)
            filters.Add(new GroupFilter(query.Groups.ToHashSet()));
        if (query.MinPrice is not null || query.MaxPrice is not null)
            filters.Add(new PriceFilter(query.MinPrice, query.MaxPrice));
        if (query.InStock)
            filters.Add(new StockFilter());
        if (query.Discounted)
            filters.Add(new SaleFilter());
        var codes = query.Options.Keys.Concat(query.Ranges.Keys).Concat(query.Flags).Distinct().ToList();
        if (codes.Count == 0)
            return filters;

        var specs = await db.ProductSpecs.AsNoTracking()
            .Where(s => codes.Contains(s.Code) && s.IsFilterable)
            .Select(s => new { s.Id, s.Code, s.Kind })
            .ToListAsync(cancellationToken);
        Guid? Spec(string code, SpecKind kind) => specs.FirstOrDefault(s => s.Code == code && s.Kind == kind)?.Id;
        var optionSpecs = query.Options.Keys.Select(code => Spec(code, SpecKind.Option)).OfType<Guid>().ToList();
        var options = optionSpecs.Count == 0
            ? []
            : await db.SpecOptions.AsNoTracking().Where(o => optionSpecs.Contains(o.SpecId)).Select(o => new { o.Id, o.SpecId, o.Code }).ToListAsync(cancellationToken);
        foreach (var (code, chosen) in query.Options)
        {
            if (Spec(code, SpecKind.Option) is not { } spec)
                continue;
            var all = options.Where(o => o.SpecId == spec).ToList();
            filters.Add(new OptionFilter(spec, all.Where(o => chosen.Contains(o.Code)).Select(o => o.Id).ToHashSet(), all.Select(o => o.Id).ToList()));
        }
        foreach (var (code, range) in query.Ranges)
        {
            if (Spec(code, SpecKind.Number) is { } spec)
                filters.Add(new NumberFilter(spec, range));
        }
        foreach (var code in query.Flags)
        {
            if (Spec(code, SpecKind.Boolean) is { } spec)
                filters.Add(new YesFilter(spec));
        }
        return filters;
    }

    /// <summary>A filter's name as the address bar has it: brand, group, price, stock, sale, o.{spec}, n.{spec}, y.{spec}.</summary>
    private static string FilterName(string key, Dictionary<Guid, SpecInfo> specs)
    {
        if (key.Length > 2 && key[1] == ':' && Guid.TryParse(key[2..], out var id) && specs.TryGetValue(id, out var spec))
            return $"{key[0]}.{spec.Code}";
        return key;
    }

    /// <summary>The scope's products and its description; a slug that names nothing is not found.</summary>
    private async Task<Result<Scoped>> ScopeAsync(
        BrowseQuery query, string language, IQueryable<Product> products, CancellationToken cancellationToken)
    {
        var locales = store.Value.LocaleList;
        var defaultLocale = store.Value.DefaultLocale;
        if (query.Category is { } categorySlug)
        {
            var category = await db.Categories.AsNoTracking()
                .Where(c => c.Slug == categorySlug || c.Translations.Any(t => t.Slug == categorySlug))
                .Select(c => new { c.Id, c.Name, c.Slug, c.ImageUrl, Texts = c.Translations.Select(t => new { t.Locale, t.Name, t.Slug, t.Description }).ToList() })
                .FirstOrDefaultAsync(cancellationToken);
            if (category is null)
                return NotFound();
            string CategorySlug(string locale) => locale == defaultLocale ? category.Slug : category.Texts.FirstOrDefault(t => t.Locale == locale)?.Slug ?? category.Slug;
            var categoryName = category.Texts.FirstOrDefault(t => t.Locale == language)?.Name ?? category.Name;
            var categoryLink = new ScopeLink(categoryName, $"c/{CategorySlug(language)}");
            var inCategory = products.Where(p => p.ProductGroup.SubCategory.CategoryId == category.Id);

            if (query.SubCategory is not { } subSlug)
            {
                var alternates = locales
                    .Where(l => l == defaultLocale || category.Texts.Any(t => t.Locale == l))
                    .Select(l => new ScopeAlternate(l, $"c/{CategorySlug(l)}"))
                    .ToList();
                var description = category.Texts.FirstOrDefault(t => t.Locale == language)?.Description;
                return new Scoped(new BrowseScope("category", categoryName, description, category.ImageUrl, categoryLink.Path, [categoryLink], alternates), inCategory, category.Id, null, null);
            }

            var sub = await db.SubCategories.AsNoTracking()
                .Where(s => s.CategoryId == category.Id && (s.Slug == subSlug || s.Translations.Any(t => t.Slug == subSlug)))
                .Select(s => new { s.Id, s.Name, s.Slug, Texts = s.Translations.Select(t => new { t.Locale, t.Name, t.Slug, t.Description }).ToList() })
                .FirstOrDefaultAsync(cancellationToken);
            if (sub is null)
                return NotFound();
            string SubSlug(string locale) => locale == defaultLocale ? sub.Slug : sub.Texts.FirstOrDefault(t => t.Locale == locale)?.Slug ?? sub.Slug;
            var subName = sub.Texts.FirstOrDefault(t => t.Locale == language)?.Name ?? sub.Name;
            var subLink = new ScopeLink(subName, $"c/{CategorySlug(language)}/{SubSlug(language)}");
            var subAlternates = locales
                .Where(l => l == defaultLocale || sub.Texts.Any(t => t.Locale == l))
                .Select(l => new ScopeAlternate(l, $"c/{CategorySlug(l)}/{SubSlug(l)}"))
                .ToList();
            return new Scoped(new BrowseScope("subcategory", subName, sub.Texts.FirstOrDefault(t => t.Locale == language)?.Description, null, subLink.Path,
                [categoryLink, subLink], subAlternates), inCategory.Where(p => p.ProductGroup.SubCategoryId == sub.Id), category.Id, sub.Id, null);
        }

        if (query.Brand is { } brandSlug)
        {
            var brand = await db.Brands.AsNoTracking()
                .Where(b => b.Slug == brandSlug || b.Translations.Any(t => t.Slug == brandSlug))
                .Select(b => new { b.Id, b.Name, b.Slug, b.Description, b.LogoUrl, Texts = b.Translations.Select(t => new { t.Locale, t.Name, t.Slug, t.Description }).ToList() })
                .FirstOrDefaultAsync(cancellationToken);
            if (brand is null)
                return NotFound();
            string BrandSlug(string locale) => locale == defaultLocale ? brand.Slug : brand.Texts.FirstOrDefault(t => t.Locale == locale)?.Slug ?? brand.Slug;
            var text = brand.Texts.FirstOrDefault(t => t.Locale == language);
            var link = new ScopeLink(text?.Name ?? brand.Name, $"b/{BrandSlug(language)}");
            var alternates = locales
                .Where(l => l == defaultLocale || brand.Texts.Any(t => t.Locale == l))
                .Select(l => new ScopeAlternate(l, $"b/{BrandSlug(l)}"))
                .ToList();
            return new Scoped(new BrowseScope("brand", link.Name, text?.Description ?? (language == defaultLocale ? brand.Description : null), brand.LogoUrl, link.Path, [link], alternates),
                products.Where(p => p.BrandId == brand.Id), null, null, brand.Id);
        }

        var kind = string.IsNullOrWhiteSpace(query.Text) ? "all" : "search";
        return new Scoped(new BrowseScope(kind, query.Text, null, null, null, [], []), products, null, null, null);
    }

    private async Task<Dictionary<Guid, SpecInfo>> SpecsAsync(IReadOnlySet<Guid> ids, string language, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return [];
        var list = ids.ToList();
        return await db.ProductSpecs.AsNoTracking()
            .Where(s => list.Contains(s.Id) && s.IsFilterable)
            .Select(s => new SpecInfo(
                s.Id, s.Code, s.Kind, s.SortOrder,
                s.Translations.Where(t => t.Locale == language).Select(t => t.Name).FirstOrDefault() ?? s.Name,
                s.Translations.Where(t => t.Locale == language).Select(t => t.GroupName).FirstOrDefault() ?? s.GroupName,
                s.Translations.Where(t => t.Locale == language).Select(t => t.Unit).FirstOrDefault() ?? s.Unit))
            .ToDictionaryAsync(s => s.Id, cancellationToken);
    }

    private async Task<List<OptionInfo>> OptionsAsync(HashSet<Guid> specIds, string language, CancellationToken cancellationToken)
    {
        if (specIds.Count == 0)
            return [];
        return await db.SpecOptions.AsNoTracking()
            .Where(o => specIds.Contains(o.SpecId))
            .OrderBy(o => o.SortOrder)
            .Select(o => new OptionInfo(o.Id, o.SpecId, o.Code, o.Translations.Where(t => t.Locale == language).Select(t => t.Value).FirstOrDefault() ?? o.Value, o.SortOrder))
            .ToListAsync(cancellationToken);
    }

    private async Task<HashSet<Guid>> BrandIdsAsync(IReadOnlyList<string> slugs, CancellationToken cancellationToken)
    {
        if (slugs.Count == 0)
            return [];
        return (await db.Brands.AsNoTracking()
            .Where(b => slugs.Contains(b.Slug) || b.Translations.Any(t => t.Slug != null && slugs.Contains(t.Slug)))
            .Select(b => b.Id)
            .ToListAsync(cancellationToken)).ToHashSet();
    }


    /// <summary>A category page offers its sub-categories with how many matching products each has.</summary>
    private async Task<IReadOnlyList<FacetLink>> SubCategoryFacetAsync(Guid? categoryId, BrowseScope? categoryScope, IReadOnlyDictionary<Guid, int> counts, string language, CancellationToken cancellationToken)
    {
        if (categoryId is not { } id || categoryScope?.Path is not { } categoryPath)
            return [];
        var subs = await db.SubCategories.AsNoTracking()
            .Where(s => s.CategoryId == id)
            .Select(s => new
            {
                s.Id,
                Name = s.Translations.Where(t => t.Locale == language).Select(t => t.Name).FirstOrDefault() ?? s.Name,
                Slug = s.Translations.Where(t => t.Locale == language).Select(t => t.Slug).FirstOrDefault() ?? s.Slug,
            })
            .ToListAsync(cancellationToken);
        return subs.Where(s => counts.GetValueOrDefault(s.Id) > 0)
            .OrderBy(s => s.Name, StringComparer.CurrentCulture)
            .Select(s => new FacetLink(s.Name, $"{categoryPath}/{s.Slug}", counts[s.Id]))
            .ToList();
    }

    /// <summary>The scope's groups (only when it has two or more, or one is chosen) with their counts.</summary>
    private async Task<IReadOnlyList<FacetValue>> GroupFacetAsync(IReadOnlyDictionary<Guid, int> counts, IReadOnlySet<Guid> present, IReadOnlyList<Guid> selected, string language, CancellationToken cancellationToken)
    {
        if (present.Count < 2 && selected.Count == 0)
            return [];
        var ids = present.ToList();
        var names = await db.ProductGroups.AsNoTracking()
            .Where(g => ids.Contains(g.Id))
            .Select(g => new { g.Id, Name = g.Translations.Where(t => t.Locale == language).Select(t => t.Name).FirstOrDefault() ?? g.Name })
            .ToListAsync(cancellationToken);
        return names.OrderBy(g => g.Name, StringComparer.CurrentCulture)
            .Select(g => new FacetValue(g.Id.ToString(), g.Name, counts.GetValueOrDefault(g.Id), selected.Contains(g.Id)))
            .ToList();
    }

    /// <summary>The scope's brands, the most products first.</summary>
    private async Task<IReadOnlyList<FacetValue>> BrandFacetAsync(IReadOnlyDictionary<Guid, int> counts, IReadOnlySet<Guid> present, HashSet<Guid> selected, string language, CancellationToken cancellationToken)
    {
        if (present.Count == 0)
            return [];
        var ids = present.ToList();
        var brands = await db.Brands.AsNoTracking()
            .Where(b => ids.Contains(b.Id))
            .Select(b => new
            {
                b.Id,
                Name = b.Translations.Where(t => t.Locale == language).Select(t => t.Name).FirstOrDefault() ?? b.Name,
                Slug = b.Translations.Where(t => t.Locale == language).Select(t => t.Slug).FirstOrDefault() ?? b.Slug,
            })
            .ToListAsync(cancellationToken);
        return brands.OrderByDescending(b => counts.GetValueOrDefault(b.Id)).ThenBy(b => b.Name, StringComparer.CurrentCulture)
            .Select(b => new FacetValue(b.Slug, b.Name, counts.GetValueOrDefault(b.Id), selected.Contains(b.Id)))
            .ToList();
    }

    /// <summary>The spec's options the scope has, in their order, with counts (0 = none under the other filters).</summary>
    private static SpecFacet OptionFacet(SpecInfo spec, List<OptionInfo> options, IReadOnlySet<Guid> present, IReadOnlyDictionary<Guid, int> counts, HashSet<Guid>? selected)
    {
        var values = options.Where(o => o.SpecId == spec.Id && present.Contains(o.Id))
            .Select(o => new FacetValue(o.Code, o.Label, counts.GetValueOrDefault(o.Id), selected?.Contains(o.Id) == true))
            .ToList();
        return new SpecFacet(spec.Code, spec.Name, spec.Group, spec.Kind.ToString(), spec.Unit, values, null, null, null, null, 0, false);
    }

    private static SpecFacet NumberFacet(SpecInfo spec, ValueSpan? counted, NumberRange? selected) =>
        new(spec.Code, spec.Name, spec.Group, spec.Kind.ToString(), spec.Unit, [], counted?.Min, counted?.Max, selected?.Min, selected?.Max, 0, false);

    private static AppError NotFound() => AppError.NotFound(NotFoundCode, "Nothing to list at this address.");
}
