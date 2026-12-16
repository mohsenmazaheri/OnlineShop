using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Browse;
using OnlineShop.Application.Common;
using OnlineShop.Application.Content;
using OnlineShop.Domain.Content;

namespace OnlineShop.Application.Seo;

/// <summary>Whether a storefront address exists.</summary>
public sealed record PathStatus(bool Exists);

/// <summary>
/// Whether a storefront address (after the locale, e.g. <c>c/phones/android</c>) names something that exists: a
/// category or subcategory, brand, landing page, blog post or content page. The web proxy asks before rendering,
/// because a streamed page cannot change its status: unknown addresses then answer a real 404, not "200 + not found"
/// (docs/SEO-MARKETING.md §8). Slugs match in any language, exactly as the pages look them up; products are checked
/// through their slug (<see cref="IProductQueries.GetSlugAsync"/>). A product listing's page from 2 on exists only while
/// the plain listing reaches it (filters only narrow a list, so a page past its end is past every filtered one's too).
/// </summary>
public sealed class PublicPathService(IApplicationDbContext db, ContentService content, LandingPageService landing, IProductBrowse browse)
{
    /// <summary>The storefront route that renders the "not found" page with status 404 (a reserved content slug).</summary>
    public const string MissingRoute = "missing";

    public const int MaxLength = 1000;

    /// <summary>The highest listing page an address may ask for (the browse query's own limit).</summary>
    public const int MaxPage = 10_000;

    /// <param name="page">The <c>page</c> of a category, brand or landing-page listing (null or 1: the first page).</param>
    public async Task<PathStatus> FindAsync(string? path, int? page = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(path) || path.Length > MaxLength || page is < 1 or > MaxPage)
            return new PathStatus(false);
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (page > 1 && ListingQuery(parts, cancellationToken) is { } listing)
            return new PathStatus(await ReachesAsync(await listing, page.Value, cancellationToken));
        var exists = parts switch
        {
            ["c", var category] => await db.Categories.AnyAsync(c => c.Slug == category || c.Translations.Any(t => t.Slug == category), cancellationToken),
            ["c", var category, var sub] => await SubCategoryExistsAsync(category, sub, cancellationToken),
            ["b", var brand] => await db.Brands.AnyAsync(b => b.Slug == brand || b.Translations.Any(t => t.Slug == brand), cancellationToken),
            ["l", var slug] => await landing.ExistsAsync(slug, cancellationToken),
            ["blog", var slug] => await content.ExistsAsync(ContentKind.Post, slug, cancellationToken),
            [var slug] => !ContentService.ReservedSlugs.Contains(slug) && await content.ExistsAsync(ContentKind.Page, slug, cancellationToken),
            _ => false,
        };
        return new PathStatus(exists);
    }

    /// <summary>The browse parameters of a product listing address (null: not a listing; empty: an unknown landing page).</summary>
    private Task<List<KeyValuePair<string, string?>>>? ListingQuery(string[] parts, CancellationToken cancellationToken) => parts switch
    {
        ["c", var category] => Task.FromResult(Pairs(("c", category))),
        ["c", var category, var sub] => Task.FromResult(Pairs(("c", category), ("s", sub))),
        ["b", var brand] => Task.FromResult(Pairs(("b", brand))),
        ["l", var slug] => LandingQueryAsync(slug, cancellationToken),
        _ => null,
    };

    private static List<KeyValuePair<string, string?>> Pairs(params (string Key, string Value)[] pairs) =>
        pairs.Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)).ToList();

    private async Task<List<KeyValuePair<string, string?>>> LandingQueryAsync(string slug, CancellationToken cancellationToken)
    {
        var query = await db.LandingPages.AsNoTracking()
            .Where(p => p.IsPublished && (p.Slug == slug || p.Translations.Any(t => t.Slug == slug)))
            .Select(p => p.Query)
            .FirstOrDefaultAsync(cancellationToken);
        return query is null ? [] : LandingQuery.Pairs(query).ToList();
    }

    /// <summary>Whether the listing (unknown: no) has a product on <paramref name="page"/>, as its page would show.</summary>
    private async Task<bool> ReachesAsync(List<KeyValuePair<string, string?>> query, int page, CancellationToken cancellationToken)
    {
        if (query.Count == 0)
            return false;
        query.Add(new("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var result = await browse.BrowseAsync(BrowseQueryParser.Parse(query), null, cancellationToken);
        return result.IsSuccess && result.Value.Total > (long)(page - 1) * result.Value.PageSize;
    }

    /// <summary>As the listing: the first category with that slug, then its subcategory.</summary>
    private async Task<bool> SubCategoryExistsAsync(string category, string sub, CancellationToken cancellationToken)
    {
        var categoryId = await db.Categories
            .Where(c => c.Slug == category || c.Translations.Any(t => t.Slug == category))
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return categoryId is { } id
            && await db.SubCategories.AnyAsync(s => s.CategoryId == id && (s.Slug == sub || s.Translations.Any(t => t.Slug == sub)), cancellationToken);
    }
}
