using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Domain.Catalog;
using OnlineShop.Domain.Sales;
using OnlineShop.Domain.Settings;
using OnlineShop.Infrastructure.Persistence.Seeding.Demo;
using OnlineShop.UnitTests.TestSupport;
using StoreOptions = OnlineShop.Application.Common.StoreOptions;

namespace OnlineShop.UnitTests.Infrastructure.Persistence;

public sealed class DemoCatalogSeederTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private async Task SeedAsync(bool enabled = true, string defaultLocale = "fa", string currency = "IRR")
    {
        await using var db = _database.CreateContext();
        var seeder = new DemoCatalogSeeder(
            db,
            Options.Create(new StoreOptions { Locales = "fa,en,hy,de,ar", DefaultLocale = defaultLocale, Currency = currency }),
            Options.Create(new DemoCatalogOptions { Enabled = enabled }),
            NullLogger<DemoCatalogSeeder>.Instance);
        await seeder.SeedAsync();
    }

    [Fact]
    public async Task Does_nothing_unless_enabled()
    {
        await SeedAsync(enabled: false);

        await using var db = _database.CreateContext();
        Assert.Empty(db.Products);
        Assert.Empty(db.Categories);
    }

    [Fact]
    public async Task Adds_every_demo_product_with_translations_images_and_specs()
    {
        await SeedAsync();

        await using var db = _database.CreateContext();
        var products = await db.Products.Include(p => p.Images).Include(p => p.SpecValues).ToListAsync();
        Assert.Equal(DemoCatalogData.AllProducts.Count(), products.Count);
        Assert.All(products, p =>
        {
            Assert.True(p.IsPublished);
            Assert.Equal(DemoCatalogData.AllProducts.Single(d => d.Sku == p.SKU).Images, p.Images.OrderBy(i => i.SortOrder).Select(i => i.Url));
            Assert.NotEmpty(p.SpecValues);
            Assert.Equal(["ar", "de", "en", "hy"], p.Translations.Select(t => t.Locale).Order());
            Assert.All(p.Translations, t => Assert.False(string.IsNullOrWhiteSpace(t.Slug)));
        });
        Assert.Equal(Enumerable.Range(1001, products.Count).Select(n => (long)n), products.Select(p => p.PublicNumber).Order());
        Assert.Equal(4, await db.Categories.CountAsync());
        Assert.All(await db.Categories.ToListAsync(), c => Assert.StartsWith("/demo/categories/", c.ImageUrl));
    }

    [Fact]
    public async Task Writes_the_default_language_into_the_items_and_converts_prices_to_the_shop_currency()
    {
        await SeedAsync(defaultLocale: "en", currency: "IRR");

        await using var db = _database.CreateContext();
        var phone = await db.Products.SingleAsync(p => p.SKU == "DEMO-PHN-001");
        Assert.Equal("Orvia X1 Smartphone, 128 GB", phone.Name);
        Assert.Equal("orvia-x1-smartphone-128-gb", phone.Slug);
        Assert.Equal("گوشی هوشمند اورویا X1 ظرفیت ۱۲۸ گیگابایت", phone.Translations.Single(t => t.Locale == "fa").Name);
        Assert.Equal(349_000_000m, phone.Price);
        Assert.Equal(399_000_000m, phone.CompareAtPrice);

        var color = await db.ProductSpecs.Include(s => s.Options).SingleAsync(s => s.Code == "color");
        Assert.Equal("Colour", color.Name);
        Assert.Equal("رنگ", color.Translations.Single(t => t.Locale == "fa").Name);
        Assert.Contains(color.Options, o => o.Code == "blue" && o.Translations.Any(t => t.Locale == "de" && t.Value == "Blau"));
    }

    [Fact]
    public async Task Stores_each_value_in_the_column_of_its_kind()
    {
        await SeedAsync();

        await using var db = _database.CreateContext();
        var values = await db.ProductSpecValues.Include(v => v.Spec).Include(v => v.Option).ToListAsync();
        Assert.All(values, v =>
        {
            switch (v.Spec.Kind)
            {
                case SpecKind.Number: Assert.NotNull(v.NumberValue); break;
                case SpecKind.Boolean: Assert.NotNull(v.BooleanValue); break;
                case SpecKind.Text: Assert.False(string.IsNullOrWhiteSpace(v.TextValue)); break;
                case SpecKind.Option: Assert.Equal(v.SpecId, v.Option!.SpecId); break;
            }
        });
    }

    [Fact]
    public async Task Adds_brands_variants_and_a_spec_template_for_every_sub_category()
    {
        await SeedAsync();

        await using var db = _database.CreateContext();
        Assert.Equal(DemoCatalogData.Brands.Order(), (await db.Brands.Select(b => b.Name).ToListAsync()).Order());
        Assert.Equal(DemoCatalogData.AllProducts.Count(p => p.Brand is not null), await db.Products.CountAsync(p => p.BrandId != null));

        var hoodie = await db.Products.Include(p => p.Variants).SingleAsync(p => p.SKU == "DEMO-FSH-003");
        Assert.Equal(8, hoodie.Variants.Count);
        Assert.Equal(hoodie.Variants.Sum(v => v.Stock), hoodie.Stock);
        Assert.All(hoodie.Variants, v => Assert.Equal(2, v.Options.Count));

        var subs = await db.SubCategories.ToListAsync();
        Assert.All(subs, s => Assert.NotEmpty(s.TemplateSpecs));
    }

    [Fact]
    public async Task Gives_demo_products_seeded_without_brands_their_brands()
    {
        await SeedAsync();
        await using (var db = _database.CreateContext())
        {
            await db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.BrandId, (Guid?)null));
            db.Brands.RemoveRange(await db.Brands.ToListAsync());
            await db.SaveChangesAsync();
        }

        await SeedAsync();

        await using var check = _database.CreateContext();
        Assert.Equal(DemoCatalogData.AllProducts.Count(p => p.Brand is not null), await check.Products.CountAsync(p => p.BrandId != null));
        Assert.Equal(DemoCatalogData.AllProducts.Count(), await check.Products.CountAsync());
        var phone = await check.Products.Include(p => p.Brand).SingleAsync(p => p.SKU == "DEMO-PHN-001");
        Assert.Equal("Orvia", phone.Brand!.Name);
    }

    [Fact]
    public async Task Images_have_texts_long_names_short_titles_and_checkout_has_shipping_methods()
    {
        await SeedAsync(defaultLocale: "fa", currency: "EUR");

        await using var db = _database.CreateContext();
        var headphones = await db.Products.Include(p => p.Images).SingleAsync(p => p.SKU == "DEMO-AUD-001");
        var image = Assert.Single(headphones.Images);
        Assert.Equal(headphones.Name, image.Alt);
        Assert.Equal("Orvia Hush kabelloser Kopfhörer mit Geräuschunterdrückung", image.AltTranslations.Single(t => t.Locale == "de").Alt);
        Assert.Equal("هدفون حذف نویز اورویا هاش", headphones.MetaTitle);
        Assert.Equal("Orvia Hush ANC-Kopfhörer", headphones.Translations.Single(t => t.Locale == "de").MetaTitle);
        Assert.Null((await db.Products.SingleAsync(p => p.SKU == "DEMO-PHN-001")).MetaTitle);

        var methods = await db.ShippingMethods.OrderBy(m => m.SortOrder).ToListAsync();
        Assert.Equal(["پست عادی", "پست سریع", "تحویل حضوری در فروشگاه"], methods.Select(m => m.Name));
        Assert.Equal((4.90m, 50m), (methods[0].Cost, methods[0].FreeOver));
        Assert.True(methods[2].IsPickup);
        Assert.Equal("Standardversand", methods[0].Translations.Single(t => t.Locale == "de").Name);
    }

    [Fact]
    public async Task Gives_older_demo_products_their_image_texts_and_titles_but_keeps_the_shops_own_shipping()
    {
        await using (var shop = _database.CreateContext())
        {
            shop.ShippingMethods.Add(new ShippingMethod { Name = "پیک" });
            await shop.SaveChangesAsync();
        }
        await SeedAsync();
        await using (var db = _database.CreateContext())
        {
            await db.ProductImages.ExecuteUpdateAsync(s => s.SetProperty(i => i.Alt, (string?)null));
            await db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.MetaTitle, (string?)null));
        }

        await SeedAsync();

        await using var check = _database.CreateContext();
        Assert.Equal("پیک", Assert.Single(await check.ShippingMethods.ToListAsync()).Name);
        Assert.All(await check.ProductImages.ToListAsync(), i => Assert.False(string.IsNullOrWhiteSpace(i.Alt)));
        Assert.Equal(DemoCatalogData.MetaTitles.Count, await check.Products.CountAsync(p => p.MetaTitle != null));
    }

    [Fact]
    public async Task A_new_demo_shop_has_a_banner_picture()
    {
        await SeedAsync();

        await using var db = _database.CreateContext();
        Assert.Equal(DemoCatalogData.Hero, (await db.StoreBranding.SingleAsync()).HeroImageUrl);
    }

    [Fact]
    public async Task A_demo_shop_with_drawings_gets_the_photos_once_and_keeps_its_own_pictures()
    {
        await SeedAsync();
        Guid drawing;
        await using (var db = _database.CreateContext())
        {
            // As the older demo left it: one drawing per product and category, no look; the shop added a picture of its own.
            await db.ProductImages.IgnoreQueryFilters().Where(i => i.SortOrder > 0).ExecuteDeleteAsync();
            await db.ProductImages.ExecuteUpdateAsync(s => s.SetProperty(i => i.Url, "/demo/products/x.svg"));
            foreach (var category in await db.Categories.ToListAsync())
                category.ImageUrl = category.ImageUrl!.Replace("/600.webp", ".svg", StringComparison.Ordinal);
            var black = await db.SpecOptions.SingleAsync(o => o.Spec.Code == "color" && o.Code == "black");
            (await db.ProductSpecValues.SingleAsync(v => v.Product.SKU == "DEMO-HOM-003" && v.Spec.Code == "color")).OptionId = black.Id;
            db.StoreBranding.RemoveRange(await db.StoreBranding.ToListAsync());
            db.StoreBranding.Add(new StoreBranding { PrimaryColor = "#123456" });
            var hoodie = await db.Products.Include(p => p.Images).SingleAsync(p => p.SKU == "DEMO-FSH-003");
            drawing = hoodie.Images.Single().Id;
            db.ProductImages.Add(new ProductImage { Url = "/api/v1/media/own/1200.webp", SortOrder = 1, ProductId = hoodie.Id });
            await db.SaveChangesAsync();
        }

        await SeedAsync();

        await using (var db = _database.CreateContext())
        {
            Assert.False(await db.ProductImages.AnyAsync(i => i.Url.EndsWith(".svg")));
            Assert.False(await db.Categories.AnyAsync(c => c.ImageUrl!.EndsWith(".svg")));
            var hoodie = await db.Products.Include(p => p.Images).SingleAsync(p => p.SKU == "DEMO-FSH-003");
            Assert.Equal(
                ["/demo/products/hoodie-beige/1200.webp", "/demo/products/hoodie-gray/1200.webp", "/api/v1/media/own/1200.webp"],
                hoodie.Images.OrderBy(i => i.SortOrder).Select(i => i.Url));
            // A new row, not the old one with another address: image search keeps its vectors by image.
            Assert.DoesNotContain(hoodie.Images, i => i.Id == drawing);
            Assert.All(hoodie.Images, i => Assert.Equal((hoodie.Name, 4), (i.Alt, i.AltTranslations.Count)));
            Assert.Equal("white", (await db.ProductSpecValues.Include(v => v.Option).SingleAsync(v => v.Product.SKU == "DEMO-HOM-003" && v.Spec.Code == "color")).Option!.Code);
            var look = await db.StoreBranding.SingleAsync();
            Assert.Equal(("#123456", DemoCatalogData.Hero), (look.PrimaryColor, look.HeroImageUrl));
            // Taking the banner picture away in the panel lasts.
            look.HeroImageUrl = null;
            await db.SaveChangesAsync();
        }

        await SeedAsync();

        await using var check = _database.CreateContext();
        Assert.Null((await check.StoreBranding.SingleAsync()).HeroImageUrl);
        Assert.Equal(DemoCatalogData.AllProducts.Sum(p => p.Images.Count()) + 1, await check.ProductImages.CountAsync());
    }

    [Fact]
    public async Task Runs_only_once()
    {
        await SeedAsync();
        await SeedAsync();

        await using var db = _database.CreateContext();
        Assert.Equal(DemoCatalogData.AllProducts.Count(), await db.Products.CountAsync());
        Assert.Equal(DemoCatalogData.Specs.Count, await db.ProductSpecs.CountAsync());
    }

    [Fact]
    public async Task Reuses_an_existing_category_and_continues_after_existing_product_numbers()
    {
        await using (var db = _database.CreateContext())
        {
            var category = new Category { Name = "کالای دیجیتال", Slug = "digital" };
            var sub = new SubCategory { Name = "متفرقه", Slug = "misc" };
            var group = new ProductGroup { Name = "متفرقه" };
            group.Products.Add(new Product { Name = "Own product", SKU = "OWN-1", PublicNumber = 1500 });
            sub.Groups.Add(group);
            category.SubCategories.Add(sub);
            db.Categories.Add(category);
            await db.SaveChangesAsync();
        }

        await SeedAsync();

        await using var check = _database.CreateContext();
        var electronics = await check.Categories.Include(c => c.SubCategories).SingleAsync(c => c.Name == "کالای دیجیتال");
        Assert.Equal("digital", electronics.Slug);
        Assert.Equal("/demo/categories/electronics/600.webp", electronics.ImageUrl);
        Assert.Contains(electronics.SubCategories, s => s.Slug == "mobile-phones");
        Assert.Equal(4, await check.Categories.CountAsync());
        Assert.Equal(1501, await check.Products.Where(p => p.SKU.StartsWith("DEMO-")).MinAsync(p => p.PublicNumber));
    }
}
