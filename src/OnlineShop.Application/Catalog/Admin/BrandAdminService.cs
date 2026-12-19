using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Media;
using OnlineShop.Application.Seo;
using OnlineShop.Domain.Catalog;

namespace OnlineShop.Application.Catalog.Admin;

/// <summary>
/// Brands for the admin: list, create, rename (texts per language, unique slug), logo, and delete. A brand that
/// products still use cannot be deleted, so no product points at a removed brand.
/// </summary>
public sealed class BrandAdminService(IApplicationDbContext db, MediaService media, IOptions<StoreOptions> store, SlugRedirectService redirects)
{
    /// <summary>Logos are small: the 300 px size is stored.</summary>
    public const int LogoSize = 300;

    private StoreOptions Store => store.Value;

    /// <summary>Every brand with all its translations and how many products use it.</summary>
    public async Task<BrandList> ListAsync(CancellationToken cancellationToken = default)
    {
        var brands = await db.Brands.AsNoTracking().ToListAsync(cancellationToken);
        var counts = await db.Products.AsNoTracking()
            .Where(p => p.BrandId != null)
            .GroupBy(p => p.BrandId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);

        var views = brands
            .OrderBy(b => b.Name, StringComparer.CurrentCulture)
            .Select(b => View(b, counts.GetValueOrDefault(b.Id)))
            .ToList();
        return new BrandList(Store.DefaultLocale, Store.LocaleList, views);
    }

    /// <summary>Adds a brand; its slug comes from the default-language name and must be free.</summary>
    public async Task<Result<BrandView>> CreateAsync(SaveBrandRequest request, CancellationToken cancellationToken = default)
    {
        var brand = new Brand { Name = "" };
        var applied = await ApplyAsync(brand, request, cancellationToken);
        if (!applied.IsSuccess)
            return applied.Error!;
        db.Brands.Add(brand);
        await db.SaveChangesAsync(cancellationToken);
        return View(brand, 0);
    }

    /// <summary>Renames a brand; changed addresses get a 301 from the old ones.</summary>
    public async Task<Result<BrandView>> UpdateAsync(Guid id, SaveBrandRequest request, CancellationToken cancellationToken = default)
    {
        var brand = await db.Brands.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (brand is null)
            return NotFound();
        var applied = await ApplyAsync(brand, request, cancellationToken);
        if (!applied.IsSuccess)
            return applied.Error!;
        await db.SaveChangesAsync(cancellationToken);
        return View(brand, await db.Products.CountAsync(p => p.BrandId == id, cancellationToken));
    }

    /// <summary>Deletes a brand no product uses (<c>catalog.has_products</c> otherwise) and its logo file.</summary>
    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var brand = await db.Brands.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (brand is null)
            return NotFound();
        if (await db.Products.AnyAsync(p => p.BrandId == id, cancellationToken))
            return AppError.Conflict(CatalogErrors.HasProducts, "Products still use this brand.");

        var logo = brand.LogoUrl;
        brand.LogoUrl = null;
        db.Brands.Remove(brand);
        await db.SaveChangesAsync(cancellationToken);
        await media.DeleteAsync(logo, cancellationToken);
        return true;
    }

    /// <summary>Replaces the brand's logo (the old uploaded files are deleted).</summary>
    public async Task<Result<string>> SetLogoAsync(Guid id, Stream upload, long length, CancellationToken cancellationToken = default)
    {
        var brand = await db.Brands.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (brand is null)
            return NotFound();
        var stored = await media.SaveImageAsync(upload, length, cancellationToken);
        if (!stored.IsSuccess)
            return stored.Error!;

        var old = brand.LogoUrl;
        brand.LogoUrl = MediaUrls.For(stored.Value.Key, LogoSize);
        await db.SaveChangesAsync(cancellationToken);
        await media.DeleteAsync(old, cancellationToken);
        return brand.LogoUrl;
    }

    /// <summary>Drops the logo and deletes its stored files after saving.</summary>
    public async Task<Result<bool>> RemoveLogoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var brand = await db.Brands.SingleOrDefaultAsync(b => b.Id == id, cancellationToken);
        if (brand is null)
            return NotFound();
        var old = brand.LogoUrl;
        brand.LogoUrl = null;
        await db.SaveChangesAsync(cancellationToken);
        await media.DeleteAsync(old, cancellationToken);
        return true;
    }

    private async Task<Result<bool>> ApplyAsync(Brand brand, SaveBrandRequest request, CancellationToken cancellationToken)
    {
        if (LocalizedTexts.Validate(request.Texts, Store) is { } error)
            return error;
        var main = LocalizedTexts.Default(request.Texts, Store.DefaultLocale);
        var slug = LocalizedTexts.SlugFor(main);
        if (await db.Brands.AnyAsync(b => b.Slug == slug && b.Id != brand.Id, cancellationToken))
            return AppError.Conflict(CatalogErrors.SlugTaken, $"A brand with slug {slug} exists.");

        // A new brand has no address yet; a changed slug leaves a 301 from the old ones.
        var before = brand.Slug.Length == 0 ? [] : Addresses(brand);
        brand.Name = main.Name;
        brand.Slug = slug;
        brand.Description = main.Description;
        LocalizedTexts.ApplyTranslations(request.Texts, Store.DefaultLocale, brand.Translations, withSlug: true, withDescription: true);
        await redirects.TrackAsync(before, Addresses(brand), cancellationToken);
        return true;
    }

    private Dictionary<string, string> Addresses(Brand brand) =>
        PublicAddresses.Of(PublicAddresses.Slugs(Store.LocaleList, brand.Slug, brand.Translations.Select(t => (t.Locale, t.Slug))), (l, s) => $"/{l}/b/{s}");

    private BrandView View(Brand b, int productCount) =>
        new(b.Id, b.LogoUrl, LocalizedTexts.Read(Store, b.Name, b.Slug, b.Description, b.Translations), productCount);

    private static AppError NotFound() => AppError.NotFound(CatalogErrors.NotFound, "No such brand.");
}
