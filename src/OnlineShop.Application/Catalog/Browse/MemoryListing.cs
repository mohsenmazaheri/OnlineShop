using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Catalog;

namespace OnlineShop.Application.Catalog.Browse;

/// <summary>
/// Counts a listing in memory: the scope's products are read as small rows (price, stock, brand, group and their
/// filterable spec values, variant options included), then filtered, counted and sorted here — right for a shop with
/// tens of thousands of products (20,000 in about 0.2 s, measured in phase 11b). The default, and the fallback of an
/// external engine (<see cref="IListingEngine"/>), which gives the same answers.
/// </summary>
public sealed class MemoryListing(IApplicationDbContext db)
{
    private sealed record Row(Guid Id, long Number, decimal Price, decimal? CompareAt, bool Available, Guid? BrandId, DateTime Created, Guid GroupId, Guid SubId, decimal Rating, int Ratings)
    {
        public bool OnSale => CompareAt > Price;
    }

    /// <param name="inScope">The published products of the request's scope (and of its text search).</param>
    public async Task<ListingCounts> CountAsync(IQueryable<Product> inScope, ListingRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inScope);
        ArgumentNullException.ThrowIfNull(request);
        var rows = await inScope
            .Select(p => new Row(p.Id, p.PublicNumber, p.Price, p.CompareAtPrice, p.Stock - p.Reserved > 0, p.BrandId, p.CreatedUtc, p.ProductGroupId, p.ProductGroup.SubCategoryId, p.RatingAverage, p.RatingCount))
            .ToListAsync(cancellationToken);

        // Filterable spec values of the scope (a variant's options count as the product's).
        var values = await db.ProductSpecValues.AsNoTracking()
            .Where(v => v.Spec.IsFilterable && inScope.Any(p => p.Id == v.ProductId))
            .Select(v => new { v.ProductId, v.SpecId, v.OptionId, v.NumberValue, v.BooleanValue })
            .ToListAsync(cancellationToken);
        var variantOptions = await db.ProductVariants.AsNoTracking()
            .Where(v => inScope.Any(p => p.Id == v.ProductId))
            .SelectMany(v => v.Options, (v, o) => new { v.ProductId, o.SpecId, o.OptionId })
            .ToListAsync(cancellationToken);
        var rowIds = rows.Select(r => r.Id).ToHashSet();
        var optionsOf = values.Where(v => v.OptionId is not null).Select(v => (v.ProductId, v.SpecId, OptionId: v.OptionId!.Value))
            .Concat(variantOptions.Select(v => (v.ProductId, v.SpecId, v.OptionId)))
            .Where(v => rowIds.Contains(v.ProductId))
            .ToLookup(v => v.ProductId);
        var numbersOf = values.Where(v => v.NumberValue is not null && rowIds.Contains(v.ProductId))
            .ToLookup(v => v.ProductId, v => (v.SpecId, Value: v.NumberValue!.Value));
        var yesOf = values.Where(v => v.BooleanValue == true && rowIds.Contains(v.ProductId))
            .ToLookup(v => v.ProductId, v => v.SpecId);

        // The filters, each a test of one row, keyed so a facet can leave its own out.
        var tests = new Dictionary<string, Func<Row, bool>>(StringComparer.Ordinal);
        foreach (var filter in request.Filters)
        {
            tests[filter.Key] = filter switch
            {
                BrandFilter brands => r => r.BrandId is { } id && brands.Ids.Contains(id),
                GroupFilter groups => r => groups.Ids.Contains(r.GroupId),
                PriceFilter price => r => new NumberRange(price.Min, price.Max).Contains(r.Price),
                StockFilter => r => r.Available,
                SaleFilter => r => r.OnSale,
                OptionFilter option => r => optionsOf[r.Id].Any(o => option.Chosen.Contains(o.OptionId)),
                NumberFilter number => r => numbersOf[r.Id].Any(n => n.SpecId == number.Spec && number.Range.Contains(n.Value)),
                YesFilter yes => r => yesOf[r.Id].Contains(yes.Spec),
                _ => throw new ArgumentOutOfRangeException(nameof(request), filter.Key, "Unknown listing filter."),
            };
        }

        // Each filter is tested once per row. A facet counts the rows that fail no filter but its own.
        var misses = new FilterMisses(rows, tests);
        var matching = rows.Where((_, i) => misses.Matches(i)).ToList();
        var index = new Dictionary<Guid, int>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
            index[rows[i].Id] = i;
        var bySpec = new SpecEntries(index, optionsOf, numbersOf, yesOf);

        var optionCounts = new Dictionary<Guid, int>();
        foreach (var spec in bySpec.OptionSpecs)
        {
            foreach (var (row, optionId) in bySpec.Options(spec))
            {
                if (misses.CountsFor(row, $"o:{spec}"))
                    optionCounts[optionId] = optionCounts.GetValueOrDefault(optionId) + 1;
            }
        }
        var numberSpans = new Dictionary<Guid, ValueSpan>();
        foreach (var spec in bySpec.NumberSpecs)
        {
            var counted = bySpec.Numbers(spec).Where(n => misses.CountsFor(n.Row, $"n:{spec}")).Select(n => n.Value).ToList();
            if (counted.Count > 0)
                numberSpans[spec] = new ValueSpan(counted.Min(), counted.Max());
        }
        var yesCounts = bySpec.YesSpecs.ToDictionary(spec => spec, spec => bySpec.Yes(spec).Count(i => misses.CountsFor(i, $"y:{spec}")));

        var priced = misses.Counted(rows, "price");
        var present = new ListingPresence(
            rows.Select(r => r.GroupId).ToHashSet(),
            rows.Where(r => r.BrandId is not null).Select(r => r.BrandId!.Value).ToHashSet(),
            optionsOf.SelectMany(g => g).Select(o => o.OptionId).ToHashSet(),
            optionsOf.SelectMany(g => g).Select(o => o.SpecId).Concat(numbersOf.SelectMany(g => g).Select(n => n.SpecId)).Concat(yesOf.SelectMany(g => g)).ToHashSet());

        return new ListingCounts(
            matching.Count,
            Order(matching, request).Select(r => r.Id).ToList(),
            present,
            matching.GroupBy(r => r.SubId).ToDictionary(g => g.Key, g => g.Count()),
            misses.Counted(rows, "group").GroupBy(r => r.GroupId).ToDictionary(g => g.Key, g => g.Count()),
            misses.Counted(rows, "brand").Where(r => r.BrandId is not null).GroupBy(r => r.BrandId!.Value).ToDictionary(g => g.Key, g => g.Count()),
            priced.Count == 0 ? null : new ValueSpan(priced.Min(r => r.Price), priced.Max(r => r.Price)),
            misses.Counted(rows, "stock").Count(r => r.Available),
            misses.Counted(rows, "sale").Count(r => r.OnSale),
            optionCounts,
            numberSpans,
            yesCounts,
            // How many each filter alone is hiding: only read when nothing matches.
            matching.Count == 0 ? request.Filters.Select(f => KeyValuePair.Create(f.Key, misses.Counted(rows, f.Key).Count)).ToList() : []);
    }

    /// <summary>
    /// The requested page in the requested order; ties go to the newer product (then the higher number), as in the
    /// engine. By score: every match, available first, then newest (the caller orders them by score, keeping this order
    /// for equal scores).
    /// </summary>
    private static IEnumerable<Row> Order(List<Row> matching, ListingRequest request)
    {
        IOrderedEnumerable<Row> sorted = request.ByScore
            ? matching.OrderByDescending(r => r.Available).ThenByDescending(r => r.Created)
            : request.Sort switch
            {
                BrowseSort.PriceAsc => matching.OrderBy(r => r.Price).ThenByDescending(r => r.Created),
                BrowseSort.PriceDesc => matching.OrderByDescending(r => r.Price).ThenByDescending(r => r.Created),
                BrowseSort.Rating => matching.OrderByDescending(r => r.Rating).ThenByDescending(r => r.Ratings).ThenByDescending(r => r.Created),
                BrowseSort.Discount => matching.OrderByDescending(r => r.OnSale ? (r.CompareAt!.Value - r.Price) / r.CompareAt.Value : 0).ThenByDescending(r => r.Created),
                _ => matching.OrderByDescending(r => r.Created),
            };
        var ordered = sorted.ThenByDescending(r => r.Number);
        return request.ByScore ? ordered : ordered.Skip(request.Skip).Take(request.Take);
    }

    /// <summary>
    /// Which filters each row fails, tested once: none (the row matches), exactly one (it still counts for that filter's
    /// own facet, so the facet shows what choosing another value would give), or more.
    /// </summary>
    private sealed class FilterMisses
    {
        private readonly int[] _count;
        private readonly string?[] _only;

        public FilterMisses(List<Row> rows, Dictionary<string, Func<Row, bool>> tests)
        {
            _count = new int[rows.Count];
            _only = new string?[rows.Count];
            for (var i = 0; i < rows.Count; i++)
            {
                foreach (var (key, test) in tests)
                {
                    if (test(rows[i]))
                        continue;
                    _count[i]++;
                    _only[i] = key;
                    if (_count[i] > 1)
                        break;
                }
            }
        }

        public bool Matches(int row) => _count[row] == 0;

        /// <summary>Whether the row passes every filter except, perhaps, <paramref name="key"/>.</summary>
        public bool CountsFor(int row, string key) => _count[row] == 0 || (_count[row] == 1 && _only[row] == key);

        public List<Row> Counted(List<Row> rows, string key) => rows.Where((_, i) => CountsFor(i, key)).ToList();
    }

    /// <summary>The rows' spec values grouped by spec once (row indexes), so each facet reads only its own.</summary>
    private sealed class SpecEntries
    {
        private readonly Dictionary<Guid, List<(int Row, Guid OptionId)>> _options = [];
        private readonly Dictionary<Guid, List<(int Row, decimal Value)>> _numbers = [];
        private readonly Dictionary<Guid, List<int>> _yes = [];

        public SpecEntries(
            Dictionary<Guid, int> index,
            ILookup<Guid, (Guid ProductId, Guid SpecId, Guid OptionId)> options,
            ILookup<Guid, (Guid SpecId, decimal Value)> numbers,
            ILookup<Guid, Guid> yes)
        {
            // A product's option can come from its own value and from its variants: count it once.
            foreach (var group in options)
            {
                var row = index[group.Key];
                foreach (var (_, specId, optionId) in group.Distinct())
                    Add(_options, specId, (row, optionId));
            }
            foreach (var group in numbers)
            {
                var row = index[group.Key];
                foreach (var (specId, value) in group)
                    Add(_numbers, specId, (row, value));
            }
            foreach (var group in yes)
            {
                var row = index[group.Key];
                foreach (var specId in group.Distinct())
                    Add(_yes, specId, row);
            }
        }

        public IEnumerable<Guid> OptionSpecs => _options.Keys;

        public IEnumerable<Guid> NumberSpecs => _numbers.Keys;

        public IEnumerable<Guid> YesSpecs => _yes.Keys;

        public List<(int Row, Guid OptionId)> Options(Guid specId) => _options.GetValueOrDefault(specId) ?? [];

        public List<(int Row, decimal Value)> Numbers(Guid specId) => _numbers.GetValueOrDefault(specId) ?? [];

        public List<int> Yes(Guid specId) => _yes.GetValueOrDefault(specId) ?? [];

        private static void Add<T>(Dictionary<Guid, List<T>> lists, Guid specId, T entry)
        {
            if (!lists.TryGetValue(specId, out var list))
                lists[specId] = list = [];
            list.Add(entry);
        }
    }
}
