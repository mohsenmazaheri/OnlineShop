using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Inventory;
using OnlineShop.Domain.Catalog;

namespace OnlineShop.Application.Catalog.Admin;

/// <summary>
/// Products for the admin: list with search, the edit form, create/update/delete. Texts follow the default-language
/// rule of <see cref="LocalizedTexts"/>; spec values are replaced by the submitted set (empty value = removed); a new
/// product gets the next public number, which is never reused (a deleted product keeps its number). The stock of a
/// product without variants goes through the <see cref="StockLedger"/>: a changed number becomes an adjustment line.
/// </summary>
public sealed class ProductAdminService(IApplicationDbContext db, IOptions<StoreOptions> store, StockLedger ledger)
{
    public const int PageSize = 20;
    private const long FirstPublicNumber = 1001;

    private StoreOptions Store => store.Value;

    /// <summary>One page of products (published or not) for the admin, by group and by name, SKU or number.</summary>
    public async Task<ProductPage> ListAsync(string? search, Guid? groupId, int page, string locale, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        var query = db.Products.AsNoTracking();
        if (groupId is { } group)
            query = query.Where(p => p.ProductGroupId == group);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var number = long.TryParse(term, out var n) ? n : -1;
            // ToLower() runs in SQL (lower()), not in .NET: the culture rules of the analyzers do not apply here.
#pragma warning disable CA1304, CA1311, CA1862
            var lower = term.ToLower();
            query = query.Where(p =>
                p.PublicNumber == number
                || p.SKU.ToLower().Contains(lower)
                || p.Name.ToLower().Contains(lower)
                || p.Translations.Any(t => t.Name.ToLower().Contains(lower)));
#pragma warning restore CA1304, CA1311, CA1862
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(p => p.PublicNumber)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .Select(p => new
            {
                p.PublicNumber,
                Name = p.Translations.Where(t => t.Locale == locale).Select(t => t.Name).FirstOrDefault() ?? p.Name,
                p.SKU,
                p.Price,
                p.Stock,
                p.IsPublished,
                Category = p.ProductGroup.SubCategory.Category.Name,
                Sub = p.ProductGroup.SubCategory.Name,
                Group = p.ProductGroup.Name,
                Image = p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url).FirstOrDefault(),
                Locales = p.Translations.Select(t => t.Locale).ToList(),
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(r => new ProductListItem(
                r.PublicNumber, r.Name, r.SKU, r.Price, r.Stock, r.IsPublished, $"{r.Category} › {r.Sub} › {r.Group}", r.Image,
                LocalizedTexts.Missing(Store, r.Locales)))
            .ToList();
        return new ProductPage(items, total, page, PageSize);
    }

    /// <summary>Everything the product editor shows: every language, specs, images, videos and variants.</summary>
    public async Task<Result<ProductEditView>> GetAsync(long number, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.AsNoTracking()
            .Include(p => p.SpecValues).ThenInclude(v => v.Spec)
            .Include(p => p.SpecValues).ThenInclude(v => v.Option)
            .Include(p => p.Images)
            .Include(p => p.Variants)
            .Include(p => p.Videos)
            .SingleOrDefaultAsync(p => p.PublicNumber == number, cancellationToken);
        return product is null ? NotFound() : await ViewAsync(product, cancellationToken);
    }

    /// <summary>The specs the editor offers, named in <paramref name="locale"/>.</summary>
    public async Task<IReadOnlyList<SpecChoice>> GetSpecsAsync(string locale, CancellationToken cancellationToken = default)
    {
        var specs = await db.ProductSpecs.AsNoTracking()
            .Include(s => s.Options)
            .OrderBy(s => s.SortOrder)
            .ToListAsync(cancellationToken);

        return specs.Select(s =>
            {
                var t = s.Translations.FirstOrDefault(x => x.Locale == locale);
                return new SpecChoice(
                    s.Code,
                    t?.Name ?? s.Name,
                    t?.GroupName ?? s.GroupName,
                    s.Kind.ToString(),
                    t?.Unit ?? s.Unit,
                    s.Options.OrderBy(o => o.SortOrder)
                        .Select(o => new SpecOptionChoice(o.Code, o.Translations.FirstOrDefault(x => x.Locale == locale)?.Value ?? o.Value))
                        .ToList());
            })
            .ToList();
    }

    public Task<Result<ProductEditView>> CreateAsync(SaveProductRequest request, CancellationToken cancellationToken = default) =>
        CreateAsync(request, StockReferences.ProductEditor, cancellationToken);

    /// <summary>Create, naming the source of the stock line (the editor, an import).</summary>
    internal async Task<Result<ProductEditView>> CreateAsync(SaveProductRequest request, string stockReference, CancellationToken cancellationToken)
    {
        var product = new Product { Name = "" };
        var applied = await ApplyAsync(product, request, cancellationToken);
        if (!applied.IsSuccess)
            return applied.Error!;

        // The next number after every product ever created (deleted ones included): numbers are never reused.
        var last = await db.Products.IgnoreQueryFilters().MaxAsync(p => (long?)p.PublicNumber, cancellationToken) ?? 0;
        product.PublicNumber = Math.Max(FirstPublicNumber, last + 1);
        return await db.InTransactionAsync(async () =>
        {
            db.Products.Add(product);
            await db.SaveChangesAsync(cancellationToken);
            return await SaveStockAsync(product, request.Stock, stockReference, cancellationToken);
        }, cancellationToken);
    }

    public Task<Result<ProductEditView>> UpdateAsync(long number, SaveProductRequest request, CancellationToken cancellationToken = default) =>
        UpdateAsync(number, request, StockReferences.ProductEditor, cancellationToken);

    /// <summary>The stock of a product without variants, then the editor view.</summary>
    private async Task<Result<ProductEditView>> SaveStockAsync(Product product, int stock, string reference, CancellationToken cancellationToken)
    {
        // With variants, the stock is theirs (set in the variant editor).
        if (!product.Variants.Any(v => !v.IsDeleted))
        {
            var stocked = await ledger.SetTotalAsync(new StockItem(product.Id, null), stock, reference, cancellationToken);
            if (!stocked.IsSuccess)
                return stocked.Error!;
        }
        return await ViewAsync(product, cancellationToken);
    }

    /// <summary>Update, naming the source of the stock line (the editor, an import).</summary>
    internal async Task<Result<ProductEditView>> UpdateAsync(long number, SaveProductRequest request, string stockReference, CancellationToken cancellationToken)
    {
        var product = await db.Products
            .Include(p => p.SpecValues).ThenInclude(v => v.Spec)
            .Include(p => p.SpecValues).ThenInclude(v => v.Option)
            .Include(p => p.Images)
            .Include(p => p.Variants)
            .Include(p => p.Videos)
            .SingleOrDefaultAsync(p => p.PublicNumber == number, cancellationToken);
        if (product is null)
            return NotFound();

        var applied = await ApplyAsync(product, request, cancellationToken);
        if (!applied.IsSuccess)
            return applied.Error!;
        return await db.InTransactionAsync(async () =>
        {
            await db.SaveChangesAsync(cancellationToken);
            return await SaveStockAsync(product, request.Stock, stockReference, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Soft delete: the product leaves the shop, its number stays taken, and orders keep their snapshot.</summary>
    public async Task<Result<bool>> DeleteAsync(long number, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.SingleOrDefaultAsync(p => p.PublicNumber == number, cancellationToken);
        if (product is null)
            return NotFound();
        db.Products.Remove(product);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<Result<bool>> ApplyAsync(Product product, SaveProductRequest request, CancellationToken cancellationToken)
    {
        if (LocalizedTexts.Validate(request.Texts, Store) is { } textError)
            return textError;
        if (!await db.ProductGroups.AnyAsync(g => g.Id == request.ProductGroupId, cancellationToken))
            return AppError.Validation(CatalogErrors.GroupRequired, "Choose an existing product group.");
        var sku = request.Sku.Trim();
        if (await db.Products.AnyAsync(p => p.SKU == sku && p.Id != product.Id, cancellationToken)
            || await db.ProductVariants.AnyAsync(v => v.Sku == sku, cancellationToken))
            return AppError.Conflict(CatalogErrors.SkuTaken, $"Another product or a variant has SKU {sku}.");
        if (request.BrandId is { } brandId && !await db.Brands.AnyAsync(b => b.Id == brandId, cancellationToken))
            return AppError.Validation(CatalogErrors.BrandNotFound, "Choose an existing brand.");

        var specs = await ResolveSpecsAsync(request.Specs, cancellationToken);
        if (!specs.IsSuccess)
            return specs.Error!;
        // A spec the variants vary by belongs to each variant, not to the product.
        var variantSpecs = product.Variants.Where(v => !v.IsDeleted).SelectMany(v => v.Options).Select(o => o.SpecId).ToHashSet();
        if (specs.Value.Any(s => variantSpecs.Contains(s.Spec.Id)))
            return AppError.Conflict(CatalogErrors.SpecIsVariant, "The variants vary by this spec; set it per variant.");

        var gtin = ProductCodes.NormalizeGtin(request.Gtin);
        if (!string.IsNullOrWhiteSpace(request.Gtin) && gtin is null)
            return AppError.Validation(CatalogErrors.GtinInvalid, $"{request.Gtin} is not a valid barcode.");

        var main = LocalizedTexts.Default(request.Texts, Store.DefaultLocale);
        product.Name = main.Name;
        product.Gtin = gtin;
        product.Mpn = string.IsNullOrWhiteSpace(request.Mpn) ? null : request.Mpn.Trim();
        product.WeightGrams = request.WeightGrams;
        product.Slug = LocalizedTexts.SlugFor(main);
        product.Description = main.Description;
        product.SKU = sku;
        product.Price = request.Price;
        product.CompareAtPrice = request.CompareAtPrice;
        product.SaleEndsUtc = request.CompareAtPrice is null ? null : request.SaleEndsUtc?.ToUniversalTime();
        product.BrandId = request.BrandId;
        product.IsPublished = request.IsPublished;
        product.ProductGroupId = request.ProductGroupId;
        LocalizedTexts.ApplyTranslations(request.Texts, Store.DefaultLocale, product.Translations, withSlug: true, withDescription: true);
        ApplySpecs(product, specs.Value);
        if (request.Seo is { } seo)
            ApplySeo(product, seo);
        return true;
    }

    /// <summary>
    /// Search texts: the default language into the product's columns, the others into its translation rows (a
    /// language without a translated name has no row, and no search texts either: its page is not indexed).
    /// </summary>
    private void ApplySeo(Product product, IReadOnlyList<SeoText> seo)
    {
        static string? Clean(string? text, int max)
        {
            var trimmed = text?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length > max ? trimmed[..max] : trimmed;
        }
        foreach (var text in seo)
        {
            var title = Clean(text.MetaTitle, 200);
            var description = Clean(text.MetaDescription, 400);
            var tags = ProductCodes.NormalizeTags(text.Tags, 500);
            if (text.Locale == Store.DefaultLocale)
            {
                (product.MetaTitle, product.MetaDescription, product.Tags) = (title, description, tags);
            }
            else if (product.Translations.FirstOrDefault(t => t.Locale == text.Locale) is { } translation)
            {
                (translation.MetaTitle, translation.MetaDescription, translation.Tags) = (title, description, tags);
            }
        }
    }

    /// <summary>The search texts in every shop language (empty where not written).</summary>
    private List<SeoText> ReadSeo(Product p) => Store.LocaleList
        .OrderBy(l => l == Store.DefaultLocale ? 0 : 1)
        .Select(l => l == Store.DefaultLocale
            ? new SeoText(l, p.MetaTitle, p.MetaDescription, p.Tags)
            : p.Translations.FirstOrDefault(t => t.Locale == l) is { } t
                ? new SeoText(l, t.MetaTitle, t.MetaDescription, t.Tags)
                : new SeoText(l, null, null, null))
        .ToList();

    private sealed record ResolvedSpec(ProductSpec Spec, decimal? Number, bool? Boolean, string? Text, SpecOption? Option);

    /// <summary>Checks every submitted value against its spec's kind; an entry without any value means "remove".</summary>
    private async Task<Result<List<ResolvedSpec>>> ResolveSpecsAsync(IReadOnlyList<ProductSpecInput> inputs, CancellationToken cancellationToken)
    {
        var codes = inputs.Select(i => i.Code).Distinct(StringComparer.Ordinal).ToList();
        var specs = await db.ProductSpecs.Include(s => s.Options).Where(s => codes.Contains(s.Code)).ToDictionaryAsync(s => s.Code, cancellationToken);
        var resolved = new List<ResolvedSpec>();

        foreach (var input in inputs)
        {
            if (!specs.TryGetValue(input.Code, out var spec))
                return AppError.Validation(CatalogErrors.SpecNotFound, $"Unknown spec {input.Code}.");
            var text = string.IsNullOrWhiteSpace(input.Text) ? null : input.Text.Trim();
            if (input.Number is null && input.Boolean is null && text is null && string.IsNullOrEmpty(input.OptionCode))
                continue;

            ResolvedSpec? value = spec.Kind switch
            {
                SpecKind.Number when input.Number is { } n => new(spec, n, null, null, null),
                SpecKind.Boolean when input.Boolean is { } b => new(spec, null, b, null, null),
                SpecKind.Text when text is { Length: <= 500 } => new(spec, null, null, text, null),
                SpecKind.Option when spec.Options.FirstOrDefault(o => o.Code == input.OptionCode) is { } option => new(spec, null, null, null, option),
                _ => null,
            };
            if (value is null)
                return AppError.Validation(CatalogErrors.SpecValueInvalid, $"The value of {input.Code} does not fit its kind.");
            resolved.Add(value);
        }
        return resolved;
    }

    private void ApplySpecs(Product product, List<ResolvedSpec> values)
    {
        // Removed values are soft-deleted (the interceptor turns Remove into IsDeleted); the view skips them.
        foreach (var existing in product.SpecValues.Where(v => !v.IsDeleted && values.All(r => r.Spec.Id != v.SpecId)).ToList())
            db.ProductSpecValues.Remove(existing);
        foreach (var value in values)
        {
            var row = product.SpecValues.FirstOrDefault(v => !v.IsDeleted && v.SpecId == value.Spec.Id);
            if (row is null)
            {
                row = new ProductSpecValue { Product = product, Spec = value.Spec };
                product.SpecValues.Add(row);
                db.ProductSpecValues.Add(row);
            }
            row.NumberValue = value.Number;
            row.BooleanValue = value.Boolean;
            row.TextValue = value.Text;
            row.Option = value.Option;
            row.OptionId = value.Option?.Id;
        }
    }

    private async Task<ProductEditView> ViewAsync(Product p, CancellationToken cancellationToken) => new(
        p.PublicNumber,
        p.SKU,
        p.Price,
        p.CompareAtPrice,
        p.Stock,
        p.IsPublished,
        p.ProductGroupId,
        LocalizedTexts.Read(Store, p.Name, p.Slug, p.Description, p.Translations),
        p.SpecValues
            .Where(v => !v.IsDeleted)
            .OrderBy(v => v.Spec.SortOrder)
            .Select(v => new ProductSpecInput(v.Spec.Code, v.NumberValue, v.BooleanValue, v.TextValue, v.Option?.Code))
            .ToList(),
        p.Images.OrderBy(i => i.SortOrder).Select(i => CatalogImageService.ToView(i, Store)).ToList(),
        p.BrandId,
        await ProductVariantService.ViewAsync(db, p.Variants.Where(v => !v.IsDeleted), cancellationToken),
        p.Gtin,
        p.Mpn,
        p.WeightGrams,
        ReadSeo(p),
        p.Videos.Where(v => !v.IsDeleted).OrderBy(v => v.SortOrder).Select(v => CatalogVideoService.ToView(v, Store)).ToList(),
        p.SaleEndsUtc);

    private static AppError NotFound() => AppError.NotFound(CatalogErrors.NotFound, "No such product.");
}
