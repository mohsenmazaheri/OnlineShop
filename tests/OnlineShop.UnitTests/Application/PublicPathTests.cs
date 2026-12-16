using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Common;
using OnlineShop.Application.Content;
using OnlineShop.Application.Seo;
using OnlineShop.Domain.Content;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class PublicPathServiceTests : DemoCatalogTestBase
{
    private readonly InMemoryFileStorage _files = new();

    private ContentService Content(AppDbContext db) => new(db, new ProductQueries(db), _files.Media(), Database.Clock, Options.Create(Store));

    private LandingPageService Landing(AppDbContext db) => new(db, TestSearch.Browse(db, Store, Database.Clock), Options.Create(Store));

    private PublicPathService Paths(AppDbContext db) => new(db, Content(db), Landing(db));

    private static SaveContentRequest Text(ContentKind kind, string slug, bool published = true, DateTime? at = null) => new(
        kind, [new ContentText("fa", "عنوان " + slug, slug, null, "متن", null, null, null)], null, [], published, at, false);

    [Fact]
    public async Task Every_address_the_shop_publishes_exists_in_any_language()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var category = await db.Categories.Include(c => c.Translations).Include(c => c.SubCategories).ThenInclude(s => s.Translations)
            .FirstAsync(c => c.Translations.Count > 0 && c.SubCategories.Any(s => s.Translations.Count > 0));
        var sub = category.SubCategories.First(s => s.Translations.Count > 0);
        var brand = await db.Brands.Include(b => b.Translations).FirstAsync();
        await Content(db).CreateAsync(Text(ContentKind.Page, "about"));
        await Content(db).CreateAsync(Text(ContentKind.Post, "news"));
        var landing = (await Landing(db).CreateAsync(new SaveLandingPageRequest(
            [new LocalizedText("fa", "پیشنهاد", "offers", null)], null, $"c={category.Slug}", true))).Value;
        var paths = Paths(db);

        // Default-language and translated slugs, as the pages find them.
        string[] found =
        [
            $"c/{category.Slug}", $"c/{category.Translations.First().Slug}", $"c/{category.Slug}/{sub.Slug}",
            $"c/{category.Translations.First().Slug}/{sub.Translations.First().Slug}", $"b/{brand.Slug}",
            $"l/{landing.Texts[0].Slug}", "blog/news", "about", "/about/",
        ];
        foreach (var path in found)
            Assert.True((await paths.FindAsync(path)).Exists, path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("c/no-such")]
    [InlineData("c/no-such/x")]
    [InlineData("b/no-such")]
    [InlineData("l/no-such")]
    [InlineData("blog/no-such")]
    [InlineData("no-such")]
    [InlineData("a/b")]
    [InlineData("c/a/b/c")]
    public async Task Unknown_addresses_do_not_exist(string? path)
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        Assert.False((await Paths(db).FindAsync(path)).Exists);
    }

    [Fact]
    public async Task Drafts_scheduled_items_other_kinds_wrong_parents_and_the_shops_own_routes_do_not_exist()
    {
        await SeedDemoAsync();
        await using var db = Database.CreateContext();
        var content = Content(db);
        await content.CreateAsync(Text(ContentKind.Page, "draft", published: false));
        await content.CreateAsync(Text(ContentKind.Page, "later", at: Database.Clock.GetUtcNow().UtcDateTime.AddDays(1)));
        await content.CreateAsync(Text(ContentKind.Post, "only-post"));
        await Landing(db).CreateAsync(new SaveLandingPageRequest([new LocalizedText("fa", "پنهان", "hidden", null)], null, "sale=1", false));
        var categories = await db.Categories.Include(c => c.SubCategories).OrderBy(c => c.Slug).Take(2).ToListAsync();
        var paths = Paths(db);

        foreach (var path in new[] { "draft", "later", "only-post", "blog/draft", "l/hidden", "search", "missing", new string('a', PublicPathService.MaxLength + 1) })
            Assert.False((await paths.FindAsync(path)).Exists, path);
        // A subcategory exists only under its own category.
        Assert.False((await paths.FindAsync($"c/{categories[1].Slug}/{categories[0].SubCategories.First().Slug}")).Exists);

        Database.Clock.Advance(TimeSpan.FromDays(2));
        Assert.True((await paths.FindAsync("later")).Exists);
        Assert.Contains(PublicPathService.MissingRoute, ContentService.ReservedSlugs);
    }
}
