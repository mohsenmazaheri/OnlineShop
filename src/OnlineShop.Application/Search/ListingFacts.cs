using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Search;

/// <summary>A value of a Number spec.</summary>
public sealed record SpecNumber(Guid SpecId, decimal Value);

/// <summary>
/// What listing filters, facets and sorts read of a product, sent to an external engine with its search documents:
/// the same values <see cref="Catalog.Browse.MemoryListing"/> reads from the database (filterable spec values, the
/// variants' options too). Language-neutral: every language's index gets the same.
/// </summary>
/// <param name="Specs">The specs it has a value of (any option, number or "yes").</param>
public sealed record ListingFacts(
    Guid ProductId,
    long Number,
    Guid CategoryId,
    Guid SubCategoryId,
    Guid GroupId,
    Guid? BrandId,
    decimal Price,
    decimal? CompareAt,
    bool Available,
    DateTime CreatedUtc,
    decimal Rating,
    int Ratings,
    IReadOnlyList<Guid> Options,
    IReadOnlyList<SpecNumber> Numbers,
    IReadOnlyList<Guid> Yes,
    IReadOnlyList<Guid> Specs)
{
    public bool OnSale => CompareAt > Price;

    /// <summary>The share of the old price taken off (0 without an offer), as the listing sorts by it.</summary>
    public decimal Discount => OnSale ? (CompareAt!.Value - Price) / CompareAt.Value : 0;

    /// <summary>The facts of published products (unpublished or deleted ones have none), read in four queries.</summary>
    public static async Task<Dictionary<Guid, ListingFacts>> LoadAsync(IApplicationDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
            return [];
        var list = ids.ToList();
        var products = await db.Products.AsNoTracking()
            .Where(p => list.Contains(p.Id) && p.IsPublished)
            .Select(p => new
            {
                p.Id, p.PublicNumber, CategoryId = p.ProductGroup.SubCategory.CategoryId, p.ProductGroup.SubCategoryId, p.ProductGroupId, p.BrandId,
                p.Price, p.CompareAtPrice, Available = p.Stock - p.Reserved > 0, p.CreatedUtc, p.RatingAverage, p.RatingCount,
            })
            .ToListAsync(cancellationToken);
        if (products.Count == 0)
            return [];
        var found = products.Select(p => p.Id).ToList();
        var values = (await db.ProductSpecValues.AsNoTracking()
            .Where(v => v.Spec.IsFilterable && found.Contains(v.ProductId))
            .Select(v => new { v.ProductId, v.SpecId, v.OptionId, v.NumberValue, v.BooleanValue })
            .ToListAsync(cancellationToken)).ToLookup(v => v.ProductId);
        var variantOptions = (await db.ProductVariants.AsNoTracking()
            .Where(v => found.Contains(v.ProductId))
            .SelectMany(v => v.Options, (v, o) => new { v.ProductId, o.SpecId, o.OptionId })
            .ToListAsync(cancellationToken)).ToLookup(o => o.ProductId);

        return products.ToDictionary(p => p.Id, p =>
        {
            var own = values[p.Id].ToList();
            var options = own.Where(v => v.OptionId is not null).Select(v => (v.SpecId, OptionId: v.OptionId!.Value))
                .Concat(variantOptions[p.Id].Select(o => (o.SpecId, o.OptionId)))
                .Distinct()
                .ToList();
            var numbers = own.Where(v => v.NumberValue is not null).Select(v => new SpecNumber(v.SpecId, v.NumberValue!.Value)).ToList();
            var yes = own.Where(v => v.BooleanValue == true).Select(v => v.SpecId).Distinct().ToList();
            return new ListingFacts(
                p.Id, p.PublicNumber, p.CategoryId, p.SubCategoryId, p.ProductGroupId, p.BrandId,
                p.Price, p.CompareAtPrice, p.Available, p.CreatedUtc, p.RatingAverage, p.RatingCount,
                options.Select(o => o.OptionId).Distinct().ToList(),
                numbers,
                yes,
                options.Select(o => o.SpecId).Concat(numbers.Select(n => n.SpecId)).Concat(yes).Distinct().ToList());
        });
    }
}
