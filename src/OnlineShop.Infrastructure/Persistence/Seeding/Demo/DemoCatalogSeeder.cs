using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Sales;
using OnlineShop.Domain.Settings;
using StoreOptions = OnlineShop.Application.Common.StoreOptions;

namespace OnlineShop.Infrastructure.Persistence.Seeding.Demo;

/// <summary>Section <c>DemoCatalog</c>: fill an empty shop with sample products for demonstrations.</summary>
public sealed class DemoCatalogOptions
{
    public const string SectionName = "DemoCatalog";

    /// <summary>Off by default. Only a demo deployment turns it on (<c>DemoCatalog__Enabled=true</c>).</summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// Adds the demo catalog (<see cref="DemoCatalogData"/>): categories, sub-categories, product groups, specs and products,
/// with every text in all five languages. The shop's default language goes into the items' own columns, the others into
/// translation rows; prices are converted to <c>Store:Currency</c>. Runs once: nothing happens when any demo product
/// (SKU prefix <see cref="SkuPrefix"/>) exists. Existing categories with the same slug or name are reused, so a shop's
/// own categories get the demo sub-categories instead of duplicates. A shop without shipping methods gets the demo ones.
/// Later starts give demo products what older versions of the demo did not have (brands, photos and a banner instead of drawings, image texts, short titles).
/// </summary>
public sealed partial class DemoCatalogSeeder(
    AppDbContext db,
    IOptions<StoreOptions> store,
    IOptions<DemoCatalogOptions> options,
    ILogger<DemoCatalogSeeder> logger)
{
    public const string SkuPrefix = "DEMO-";
    private const long FirstPublicNumber = 1001;

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled)
            return;
        var baseLocale = DemoText.Locales.Contains(store.Value.DefaultLocale) ? store.Value.DefaultLocale : "en";
        if (await db.Products.IgnoreQueryFilters().AnyAsync(p => p.SKU.StartsWith(SkuPrefix), cancellationToken))
        {
            await AddMissingBrandsAsync(cancellationToken);
            await AddLookAsync(await ReplaceDrawingsAsync(cancellationToken), cancellationToken);
            await AddMissingTextsAsync(baseLocale, cancellationToken);
            return;
        }

        var currency = store.Value.Currency;

        var specs = await EnsureSpecsAsync(baseLocale, cancellationToken);
        var brands = await EnsureBrandsAsync(cancellationToken);
        var nextNumber = Math.Max(
            FirstPublicNumber,
            (await db.Products.IgnoreQueryFilters().MaxAsync(p => (long?)p.PublicNumber, cancellationToken) ?? 0) + 1);

        var categories = await db.Categories
            .Include(c => c.SubCategories).ThenInclude(s => s.Groups)
            .ToListAsync(cancellationToken);

        var added = 0;
        foreach (var demoCategory in DemoCatalogData.Categories)
        {
            var category = categories.FirstOrDefault(c => c.Slug == demoCategory.Slug || Matches(c.Name, demoCategory.Name));
            if (category is null)
            {
                category = new Category { Name = demoCategory.Name.For(baseLocale), Slug = demoCategory.Slug };
                db.Categories.Add(category);
                categories.Add(category);
            }
            category.ImageUrl ??= demoCategory.Image;
            AddMissingTranslations(category.Translations, demoCategory.Name, baseLocale, withSlug: true);

            foreach (var demoSub in demoCategory.SubCategories)
            {
                var sub = category.SubCategories.FirstOrDefault(s => s.Slug == demoSub.Slug || Matches(s.Name, demoSub.Name));
                if (sub is null)
                {
                    sub = new SubCategory { Name = demoSub.Name.For(baseLocale), Slug = demoSub.Slug };
                    category.SubCategories.Add(sub);
                    db.SubCategories.Add(sub);
                }
                AddMissingTranslations(sub.Translations, demoSub.Name, baseLocale, withSlug: true);
                // The sub-category's spec template: the specs its demo products have (only when it has none yet).
                if (sub.TemplateSpecs.Count == 0)
                {
                    foreach (var code in demoSub.Groups.SelectMany(g => g.Products).SelectMany(p => p.Specs).Select(v => v.Spec).Distinct())
                        sub.TemplateSpecs.Add(new TemplateSpec { SpecId = specs[code].Spec.Id });
                }

                foreach (var demoGroup in demoSub.Groups)
                {
                    var group = sub.Groups.FirstOrDefault(g => Matches(g.Name, demoGroup.Name));
                    if (group is null)
                    {
                        group = new ProductGroup { Name = demoGroup.Name.For(baseLocale) };
                        sub.Groups.Add(group);
                        db.ProductGroups.Add(group);
                    }
                    AddMissingTranslations(group.Translations, demoGroup.Name, baseLocale, withSlug: false);

                    foreach (var demoProduct in demoGroup.Products)
                    {
                        var product = CreateProduct(demoProduct, nextNumber++, baseLocale, currency, specs, brands);
                        group.Products.Add(product);
                        db.Products.Add(product);
                        added++;
                    }
                }
            }
        }

        if (!await db.ShippingMethods.IgnoreQueryFilters().AnyAsync(cancellationToken))
            AddShippingMethods(baseLocale, currency);

        await db.SaveChangesAsync(cancellationToken);
        await AddLookAsync(older: false, cancellationToken);
        LogSeeded(logger, added, baseLocale, currency);
    }

    private void AddShippingMethods(string baseLocale, string currency)
    {
        var sortOrder = 0;
        foreach (var demo in DemoCatalogData.ShippingMethods)
        {
            var method = new ShippingMethod
            {
                Name = demo.Name.For(baseLocale),
                Description = demo.Description.For(baseLocale),
                IsPickup = demo.Pickup,
                Cost = demo.CostEur == 0 ? 0 : DemoPrices.Convert(demo.CostEur, currency),
                FreeOver = demo.FreeOverEur is { } free ? DemoPrices.Convert(free, currency) : null,
                MinDays = demo.MinDays,
                MaxDays = demo.MaxDays,
                SortOrder = sortOrder++,
            };
            foreach (var locale in DemoText.Locales.Where(l => l != baseLocale))
                method.Translations.Add(new CatalogTranslation { Locale = locale, Name = demo.Name.For(locale), Description = demo.Description.For(locale) });
            db.ShippingMethods.Add(method);
        }
    }

    /// <summary>The image's alternative text and the short search title of a demo product, in every language.</summary>
    private static void ApplyTexts(Product product, DemoProduct demo, string baseLocale)
    {
        foreach (var image in product.Images.Where(i => string.IsNullOrWhiteSpace(i.Alt)))
        {
            image.Alt = demo.Name.For(baseLocale);
            foreach (var locale in DemoText.Locales.Where(l => l != baseLocale && image.AltTranslations.All(t => t.Locale != l)))
                image.AltTranslations.Add(new ImageAltTranslation { Locale = locale, Alt = demo.Name.For(locale) });
        }

        if (!DemoCatalogData.MetaTitles.TryGetValue(demo.Sku, out var title))
            return;
        product.MetaTitle ??= title.For(baseLocale);
        foreach (var translation in product.Translations.Where(t => t.MetaTitle is null && DemoText.Locales.Contains(t.Locale)))
            translation.MetaTitle = title.For(translation.Locale);
    }

    /// <summary>Demo products seeded before they had image texts and short titles get them (only where still empty).</summary>
    private async Task AddMissingTextsAsync(string baseLocale, CancellationToken cancellationToken)
    {
        var demos = DemoCatalogData.AllProducts.ToDictionary(p => p.Sku, StringComparer.Ordinal);
        var skus = demos.Keys.ToList();
        var titled = DemoCatalogData.MetaTitles.Keys.ToList();
        var products = await db.Products.Include(p => p.Images)
            .Where(p => skus.Contains(p.SKU) && (p.Images.Any(i => i.Alt == null) || (p.MetaTitle == null && titled.Contains(p.SKU))))
            .ToListAsync(cancellationToken);
        if (products.Count == 0)
            return;
        foreach (var product in products)
            ApplyTexts(product, demos[product.SKU], baseLocale);
        await db.SaveChangesAsync(cancellationToken);
        LogTextsAdded(logger, products.Count);
    }

    private Product CreateProduct(DemoProduct demo, long number, string baseLocale, string currency, SpecLookup specs, Dictionary<string, Brand> brands)
    {
        var name = demo.Name.For(baseLocale);
        var product = new Product
        {
            Name = name,
            Description = demo.Description.For(baseLocale),
            SKU = demo.Sku,
            PublicNumber = number,
            Slug = Slugs.From(name),
            Price = DemoPrices.Convert(demo.PriceEur, currency),
            CompareAtPrice = demo.CompareAtEur is { } compareAt ? DemoPrices.Convert(compareAt, currency) : null,
            Stock = demo.Stock,
            IsPublished = true,
            Brand = demo.Brand is null ? null : brands[demo.Brand],
        };
        foreach (var url in demo.Images)
            product.Images.Add(new ProductImage { Url = url, SortOrder = product.Images.Count });

        foreach (var locale in DemoText.Locales.Where(l => l != baseLocale))
        {
            var translated = demo.Name.For(locale);
            product.Translations.Add(new CatalogTranslation
            {
                Locale = locale,
                Name = translated,
                Slug = Slugs.From(translated),
                Description = demo.Description.For(locale),
            });
        }

        foreach (var value in demo.Specs)
        {
            var (spec, optionsByCode) = specs[value.Spec];
            product.SpecValues.Add(new ProductSpecValue
            {
                Spec = spec,
                NumberValue = value.Number,
                BooleanValue = value.Boolean,
                TextValue = value.Text,
                Option = value.Option is null ? null : optionsByCode[value.Option],
            });
        }

        var sortOrder = 0;
        foreach (var demoVariant in demo.Variants ?? [])
        {
            var variant = new ProductVariant { Sku = demoVariant.Sku, Stock = demoVariant.Stock, SortOrder = sortOrder++, Product = product };
            foreach (var choice in demoVariant.Options)
            {
                var (spec, optionsByCode) = specs[choice.Spec];
                variant.Options.Add(new VariantOption { SpecId = spec.Id, OptionId = optionsByCode[choice.Option!].Id });
            }
            product.Variants.Add(variant);
            db.ProductVariants.Add(variant);
        }
        if (product.Variants.Count > 0)
            product.Stock = product.Variants.Sum(v => v.Stock);

        ApplyTexts(product, demo, baseLocale);
        return product;
    }

    /// <summary>
    /// Demo shops seeded while the demo had drawings (<c>/demo/….svg</c>) get today's photos: a new row for each, since image
    /// search keeps its vectors by image. Pictures the shop uploaded itself stay. True when there were drawings.
    /// </summary>
    private async Task<bool> ReplaceDrawingsAsync(CancellationToken cancellationToken)
    {
        var categories = DemoCatalogData.Categories.ToDictionary(c => $"/demo/categories/{c.Slug}.svg", c => c.Image, StringComparer.Ordinal);
        var drawnCategories = await db.Categories.Where(c => c.ImageUrl != null && categories.Keys.Contains(c.ImageUrl)).ToListAsync(cancellationToken);
        foreach (var category in drawnCategories)
            category.ImageUrl = categories[category.ImageUrl!];

        var demos = DemoCatalogData.AllProducts.ToDictionary(p => p.Sku, StringComparer.Ordinal);
        var products = await db.Products.Include(p => p.Images).Include(p => p.SpecValues).ThenInclude(v => v.Option)
            .Where(p => demos.Keys.Contains(p.SKU) && p.Images.Any(i => EF.Functions.Like(i.Url, "/demo/%.svg")))
            .ToListAsync(cancellationToken);
        var colours = products.Count == 0
            ? []
            : await db.SpecOptions.Where(o => o.Spec.Code == "color").ToDictionaryAsync(o => o.Code, StringComparer.Ordinal, cancellationToken);
        foreach (var product in products)
        {
            var demo = demos[product.SKU];
            // The colour is the photo's (the coffee maker was drawn black and is white).
            if (demo.Specs.FirstOrDefault(v => v.Spec == "color")?.Option is { } code && colours.TryGetValue(code, out var colour)
                && product.SpecValues.FirstOrDefault(v => v.Option?.SpecId == colour.SpecId) is { } value)
                value.Option = colour;
            foreach (var drawing in product.Images.Where(IsDrawing).ToList())
            {
                product.Images.Remove(drawing);
                db.ProductImages.Remove(drawing);
            }
            // The photos come first; the shop's own pictures keep their order behind them.
            var own = product.Images.OrderBy(i => i.SortOrder).ToList();
            foreach (var url in demo.Images)
            {
                var image = new ProductImage { Url = url, ProductId = product.Id };
                product.Images.Add(image);
                db.ProductImages.Add(image);
            }
            var sortOrder = 0;
            foreach (var image in product.Images.Except(own).Concat(own).ToList())
                image.SortOrder = sortOrder++;
        }
        if (products.Count == 0 && drawnCategories.Count == 0)
            return false;
        await db.SaveChangesAsync(cancellationToken);
        LogDrawingsReplaced(logger, products.Count);
        return true;
    }

    private static bool IsDrawing(ProductImage image) =>
        image.Url.StartsWith("/demo/", StringComparison.Ordinal) && image.Url.EndsWith(".svg", StringComparison.Ordinal);

    /// <summary>
    /// The demo's banner picture, for a demo shop whose look nobody has saved yet. An <paramref name="older"/> one, which
    /// just got its photos, also gets it where its look has none; never again later, so removing it in the panel lasts.
    /// </summary>
    private async Task AddLookAsync(bool older, CancellationToken cancellationToken)
    {
        var branding = await db.StoreBranding.OrderBy(b => b.CreatedUtc).FirstOrDefaultAsync(cancellationToken);
        if (branding is null)
            db.StoreBranding.Add(branding = new StoreBranding());
        else if (!older)
            return;
        branding.HeroImageUrl ??= DemoCatalogData.Hero;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Demo shops seeded before the demo products had brands get them (only demo products without any brand; nothing to do
    /// once done), so their brand pages and brand sitemap are not empty.
    /// </summary>
    private async Task AddMissingBrandsAsync(CancellationToken cancellationToken)
    {
        var wanted = DemoCatalogData.AllProducts.Where(p => p.Brand is not null).ToDictionary(p => p.Sku, p => p.Brand!, StringComparer.Ordinal);
        var skus = wanted.Keys.ToList();
        var products = await db.Products.Where(p => p.BrandId == null && skus.Contains(p.SKU)).ToListAsync(cancellationToken);
        if (products.Count == 0)
            return;
        var brands = await EnsureBrandsAsync(cancellationToken);
        foreach (var product in products)
            product.Brand = brands[wanted[product.SKU]];
        await db.SaveChangesAsync(cancellationToken);
        LogBrandsAdded(logger, products.Count);
    }

    /// <summary>The demo brands, reusing any with the same name.</summary>
    private async Task<Dictionary<string, Brand>> EnsureBrandsAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Brands.ToListAsync(cancellationToken);
        var lookup = new Dictionary<string, Brand>(StringComparer.Ordinal);
        foreach (var name in DemoCatalogData.Brands)
        {
            var brand = existing.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
            if (brand is null)
            {
                brand = new Brand { Name = name, Slug = Slugs.From(name) };
                db.Brands.Add(brand);
            }
            lookup[name] = brand;
        }
        return lookup;
    }

    /// <summary>The demo specs, reusing any with the same code (a real shop may already have "color").</summary>
    private async Task<SpecLookup> EnsureSpecsAsync(string baseLocale, CancellationToken cancellationToken)
    {
        var existing = await db.ProductSpecs.Include(s => s.Options).ToDictionaryAsync(s => s.Code, cancellationToken);
        var lookup = new SpecLookup();
        var sortOrder = existing.Count == 0 ? 0 : existing.Values.Max(s => s.SortOrder) + 1;

        foreach (var demo in DemoCatalogData.Specs)
        {
            if (!existing.TryGetValue(demo.Code, out var spec))
            {
                spec = new ProductSpec
                {
                    Code = demo.Code,
                    Name = demo.Name.For(baseLocale),
                    GroupName = demo.Group.For(baseLocale),
                    Unit = demo.Unit?.For(baseLocale),
                    Kind = demo.Kind,
                    SortOrder = sortOrder++,
                    IsFilterable = demo.Filterable,
                    IsComparable = true,
                    Better = demo.Better,
                    ShowInSummary = demo.Summary,
                };
                foreach (var locale in DemoText.Locales.Where(l => l != baseLocale))
                {
                    spec.Translations.Add(new SpecTranslation
                    {
                        Locale = locale, Name = demo.Name.For(locale), GroupName = demo.Group.For(locale), Unit = demo.Unit?.For(locale),
                    });
                }
                db.ProductSpecs.Add(spec);
            }

            var optionSort = 0;
            foreach (var demoOption in demo.Options ?? [])
            {
                if (spec.Options.Any(o => o.Code == demoOption.Code))
                    continue;
                var option = new SpecOption { Code = demoOption.Code, Value = demoOption.Value.For(baseLocale), SortOrder = optionSort++ };
                foreach (var locale in DemoText.Locales.Where(l => l != baseLocale))
                    option.Translations.Add(new SpecOptionTranslation { Locale = locale, Value = demoOption.Value.For(locale) });
                spec.Options.Add(option);
                db.SpecOptions.Add(option);
            }

            lookup[demo.Code] = (spec, spec.Options.ToDictionary(o => o.Code));
        }

        return lookup;
    }

    private static void AddMissingTranslations(ICollection<CatalogTranslation> translations, DemoText text, string baseLocale, bool withSlug)
    {
        foreach (var locale in DemoText.Locales.Where(l => l != baseLocale && translations.All(t => t.Locale != l)))
        {
            var name = text.For(locale);
            translations.Add(new CatalogTranslation { Locale = locale, Name = name, Slug = withSlug ? Slugs.From(name) : null });
        }
    }

    /// <summary>An existing item matches a demo item when its name equals the demo name in any language.</summary>
    private static bool Matches(string name, DemoText text) =>
        DemoText.Locales.Any(l => string.Equals(name.Trim(), text.For(l), StringComparison.OrdinalIgnoreCase));

    private sealed class SpecLookup : Dictionary<string, (ProductSpec Spec, Dictionary<string, SpecOption> Options)>
    {
        public SpecLookup() : base(StringComparer.Ordinal) { }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo catalog added: {Count} products (base language {Locale}, prices in {Currency}).")]
    private static partial void LogSeeded(ILogger logger, int count, string locale, string currency);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo catalog: drawings of {Count} demo products replaced with photos.")]
    private static partial void LogDrawingsReplaced(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo catalog: brands added to {Count} demo products seeded without them.")]
    private static partial void LogBrandsAdded(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo catalog: image texts and short titles added to {Count} demo products.")]
    private static partial void LogTextsAdded(ILogger logger, int count);
}
