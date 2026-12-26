using OnlineShop.Application.Catalog;
using OnlineShop.Application.Media;
using OnlineShop.Domain.Catalog;
using OnlineShop.Infrastructure.Persistence.Seeding.Demo;

namespace OnlineShop.UnitTests.Infrastructure.Persistence;

/// <summary>Checks the hand-written demo content itself: complete in every language, consistent, images present.</summary>
public sealed class DemoCatalogDataTests
{
    private static readonly List<DemoProduct> Products = DemoCatalogData.AllProducts.ToList();

    private static IEnumerable<DemoText> AllTexts() =>
        DemoCatalogData.Categories.Select(c => c.Name)
            .Concat(DemoCatalogData.Categories.SelectMany(c => c.SubCategories).Select(s => s.Name))
            .Concat(DemoCatalogData.Categories.SelectMany(c => c.SubCategories).SelectMany(s => s.Groups).Select(g => g.Name))
            .Concat(Products.SelectMany(p => new[] { p.Name, p.Description }))
            .Concat(DemoCatalogData.Specs.SelectMany(s => new[] { s.Name, s.Group }.Concat(s.Unit is null ? [] : [s.Unit])))
            .Concat(DemoCatalogData.Specs.SelectMany(s => s.Options ?? []).Select(o => o.Value));

    [Fact]
    public void Every_text_is_written_in_every_language()
    {
        Assert.All(AllTexts(), text => Assert.All(DemoText.Locales, l => Assert.False(string.IsNullOrWhiteSpace(text.For(l)), $"{text.En}: {l} missing")));
        // Every product name gives a usable slug in every language.
        Assert.All(Products, p => Assert.All(DemoText.Locales, l => Assert.NotEmpty(Slugs.From(p.Name.For(l)))));
    }

    [Fact]
    public void Skus_are_unique_demo_skus_and_prices_make_sense()
    {
        Assert.Equal(Products.Count, Products.Select(p => p.Sku).Distinct().Count());
        Assert.All(Products, p =>
        {
            Assert.StartsWith(DemoCatalogSeeder.SkuPrefix, p.Sku);
            Assert.True(p.PriceEur > 0);
            Assert.True(p.CompareAtEur is null || p.CompareAtEur > p.PriceEur, $"{p.Sku}: the old price must be higher");
            Assert.True(p.Stock > 0);
        });
        Assert.True(Products.Count >= 20);
    }

    [Fact]
    public void Every_value_matches_its_spec_kind_and_options()
    {
        var specs = DemoCatalogData.Specs.ToDictionary(s => s.Code);
        Assert.Equal(specs.Count, DemoCatalogData.Specs.Count);

        foreach (var product in Products)
        {
            Assert.Equal(product.Specs.Count, product.Specs.Select(v => v.Spec).Distinct().Count());
            foreach (var value in product.Specs)
            {
                Assert.True(specs.TryGetValue(value.Spec, out var spec), $"{product.Sku}: unknown spec {value.Spec}");
                var set = new object?[] { value.Number, value.Boolean, value.Text, value.Option }.Count(v => v is not null);
                Assert.Equal(1, set);
                switch (spec.Kind)
                {
                    case SpecKind.Number: Assert.NotNull(value.Number); break;
                    case SpecKind.Boolean: Assert.NotNull(value.Boolean); break;
                    case SpecKind.Text: Assert.NotNull(value.Text); break;
                    case SpecKind.Option: Assert.Contains(spec.Options!, o => o.Code == value.Option); break;
                }
            }
        }
    }

    [Fact]
    public void Brands_and_variants_are_consistent()
    {
        var specs = DemoCatalogData.Specs.ToDictionary(s => s.Code);
        Assert.All(Products.Where(p => p.Brand is not null), p => Assert.Contains(p.Brand!, DemoCatalogData.Brands));
        Assert.All(DemoCatalogData.Brands, b => Assert.Contains(Products, p => p.Brand == b));

        var variants = Products.SelectMany(p => (p.Variants ?? []).Select(v => (Product: p, Variant: v))).ToList();
        Assert.NotEmpty(variants);
        Assert.Equal(variants.Count, variants.Select(v => v.Variant.Sku).Distinct().Count());
        Assert.All(variants, v =>
        {
            Assert.DoesNotContain(v.Variant.Sku, Products.Select(p => p.Sku));
            Assert.All(v.Variant.Options, o =>
            {
                Assert.Equal(SpecKind.Option, specs[o.Spec].Kind);
                Assert.Contains(specs[o.Spec].Options!, x => x.Code == o.Option);
                // A variant spec is not also one of the product's own values.
                Assert.DoesNotContain(v.Product.Specs, s => s.Spec == o.Spec);
            });
        });
        // Every combination once per product, and the product's stock is their sum.
        foreach (var product in Products.Where(p => p.Variants is { Count: > 0 }))
        {
            Assert.Equal(product.Variants!.Count, product.Variants.Select(v => string.Join("|", v.Options.Select(o => o.Option))).Distinct().Count());
            Assert.Equal(product.Stock, product.Variants.Sum(v => v.Stock));
        }
    }

    [Fact]
    public void Search_titles_leave_room_for_the_shop_name()
    {
        // "{title} | {shop}" within the 60 characters search results show, for a shop name of up to 17 characters.
        Assert.All(DemoCatalogData.MetaTitles.Keys, sku => Assert.Contains(Products, p => p.Sku == sku));
        Assert.All(Products, p => Assert.All(DemoText.Locales, l =>
        {
            var title = DemoCatalogData.MetaTitles.TryGetValue(p.Sku, out var meta) ? meta.For(l) : p.Name.For(l);
            Assert.True(title.Length <= 40, $"{p.Sku} {l}: {title.Length} characters");
        }));
    }

    [Fact]
    public void Shipping_methods_are_written_in_every_language()
    {
        Assert.All(DemoCatalogData.ShippingMethods, m => Assert.All(DemoText.Locales, l =>
        {
            Assert.False(string.IsNullOrWhiteSpace(m.Name.For(l)));
            Assert.False(string.IsNullOrWhiteSpace(m.Description.For(l)));
        }));
        Assert.Single(DemoCatalogData.ShippingMethods, m => m.Pickup);
    }

    [Fact]
    public void Every_image_exists_in_the_web_app_in_every_size()
    {
        var publicFolder = Path.Combine(RepositoryRoot(), "apps", "web", "public");
        var images = Products.SelectMany(p => p.Images).Concat(DemoCatalogData.Categories.Select(c => c.Image)).Append(DemoCatalogData.Hero).ToList();

        Assert.All(images, url => Assert.All(MediaUrls.Sizes, size =>
        {
            var path = Path.Combine(publicFolder, url[1..url.LastIndexOf('/')], $"{size}.webp");
            Assert.True(File.Exists(path), $"missing {path}");
        }));
        // Nothing is left over: every picture in the folder belongs to something.
        var folders = Directory.GetFiles(Path.Combine(publicFolder, "demo"), "1200.webp", SearchOption.AllDirectories);
        Assert.Equal(images.Distinct().Count(), folders.Length);
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "OnlineShop.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("OnlineShop.sln not found above the test folder.");
    }
}
