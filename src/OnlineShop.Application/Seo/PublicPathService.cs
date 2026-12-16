using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Catalog;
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
/// through their slug (<see cref="IProductQueries.GetSlugAsync"/>).
/// </summary>
public sealed class PublicPathService(IApplicationDbContext db, ContentService content, LandingPageService landing)
{
    /// <summary>The storefront route that renders the "not found" page with status 404 (a reserved content slug).</summary>
    public const string MissingRoute = "missing";

    public const int MaxLength = 1000;

    public async Task<PathStatus> FindAsync(string? path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(path) || path.Length > MaxLength)
            return new PathStatus(false);
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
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
