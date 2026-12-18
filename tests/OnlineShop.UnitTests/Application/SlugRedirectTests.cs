using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Catalog.Admin;
using OnlineShop.Application.Content;
using OnlineShop.Application.Seo;
using OnlineShop.Domain.Content;
using OnlineShop.Domain.Seo;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class SlugRedirectTests : DemoCatalogTestBase
{
    private readonly InMemoryFileStorage _files = new();

    private BrandAdminService Brands(AppDbContext db) => new(db, _files.Media(), Options.Create(Store), new SlugRedirectService(db));

    private CatalogTreeService Tree(AppDbContext db) => new(db, Options.Create(Store), new SlugRedirectService(db));

    private ContentService Content(AppDbContext db) => new(db, new ProductQueries(db), _files.Media(), Database.Clock, Options.Create(Store), new SlugRedirectService(db));

    private static SaveBrandRequest Brand(string fa, string? faSlug = null, string en = "", string? enSlug = null) =>
        new([new LocalizedText("fa", fa, faSlug, null), new LocalizedText("en", en, enSlug, null)]);

    private static SaveCatalogNodeRequest Node(string fa, string? faSlug = null, string en = "", string? enSlug = null) =>
        new([new LocalizedText("fa", fa, faSlug, null), new LocalizedText("en", en, enSlug, null)]);

    private static SaveContentRequest Text(ContentKind kind, string slug, bool published = true) =>
        new(kind, [new ContentText("fa", "عنوان", slug, null, "متن", null, null, null)], null, [], published, null, false);

    private async Task<List<(string From, string? To)>> RedirectsAsync()
    {
        await using var db = Database.CreateContext();
        return (await db.Redirects.AsNoTracking().OrderBy(r => r.FromPath).ToListAsync())
            .Select(r => (r.FromPath, r.ToPath)).ToList();
    }

    [Fact]
    public void Every_language_uses_its_own_slug_or_the_default_one()
    {
        var slugs = PublicAddresses.Slugs(["fa", "en", "de"], "گوشی", [("en", "phones"), ("de", null)]);

        Assert.Equal(new Dictionary<string, string> { ["fa"] = "گوشی", ["en"] = "phones", ["de"] = "گوشی" }, slugs);
        Assert.Equal("/en/b/phones", PublicAddresses.Of(slugs, (l, s) => $"/{l}/b/{s}")["en"]);
    }

    [Fact]
    public async Task A_renamed_brand_leaves_a_301_from_each_old_address()
    {
        await using var db = Database.CreateContext();
        var brands = Brands(db);
        var nova = (await brands.CreateAsync(Brand("نوا", "nova", "Nova", "nova-en"))).Value;
        Assert.Empty(await RedirectsAsync());

        await brands.UpdateAsync(nova.Id, Brand("نوا", "nova-plus", "Nova", "nova-en"));

        // The default slug moved: Persian and every untranslated language; English kept its own slug.
        Assert.Equal(
            [("/ar/b/nova", "/ar/b/nova-plus"), ("/de/b/nova", "/de/b/nova-plus"), ("/fa/b/nova", "/fa/b/nova-plus"), ("/hy/b/nova", "/hy/b/nova-plus")],
            await RedirectsAsync());
        Assert.All(await db.Redirects.AsNoTracking().ToListAsync(), r => Assert.Equal(RedirectKind.Permanent, r.Kind));
    }

    [Fact]
    public async Task Renaming_again_keeps_one_hop_and_taking_an_old_slug_back_drops_its_redirect()
    {
        await using var db = Database.CreateContext();
        var brands = Brands(db);
        var id = (await brands.CreateAsync(Brand("الف", "a"))).Value.Id;

        await brands.UpdateAsync(id, Brand("الف", "b"));
        await brands.UpdateAsync(id, Brand("الف", "c"));
        Assert.Contains(("/fa/b/a", "/fa/b/c"), await RedirectsAsync());
        Assert.Contains(("/fa/b/b", "/fa/b/c"), await RedirectsAsync());

        await brands.UpdateAsync(id, Brand("الف", "a"));
        var redirects = await RedirectsAsync();
        Assert.DoesNotContain(redirects, r => r.From == "/fa/b/a");
        Assert.Contains(("/fa/b/b", "/fa/b/a"), redirects);
        Assert.Contains(("/fa/b/c", "/fa/b/a"), redirects);
    }

    [Fact]
    public async Task A_new_item_at_a_redirected_address_takes_it_over()
    {
        await using var db = Database.CreateContext();
        db.Redirects.Add(new Redirect { FromPath = "/fa/b/old-shop-brand", ToPath = "/fa", Kind = RedirectKind.Permanent });
        await db.SaveChangesAsync();

        await Brands(db).CreateAsync(Brand("برند", "old-shop-brand"));

        Assert.DoesNotContain(await RedirectsAsync(), r => r.From == "/fa/b/old-shop-brand");
    }

    [Fact]
    public async Task A_renamed_category_moves_its_subcategories_addresses_too()
    {
        await using var db = Database.CreateContext();
        var tree = Tree(db);
        var phones = (await tree.CreateCategoryAsync(Node("گوشی", "phones", "Phones", "phones-en"))).Value;
        var android = (await tree.CreateSubCategoryAsync(phones.Id, Node("اندروید", "android"))).Value;

        await tree.UpdateCategoryAsync(phones.Id, Node("موبایل", "mobile", "Phones", "phones-en"));
        var redirects = await RedirectsAsync();
        Assert.Contains(("/fa/c/phones", "/fa/c/mobile"), redirects);
        Assert.Contains(("/fa/c/phones/android", "/fa/c/mobile/android"), redirects);
        Assert.Contains(("/de/c/phones/android", "/de/c/mobile/android"), redirects);
        Assert.DoesNotContain(redirects, r => r.From.StartsWith("/en/", StringComparison.Ordinal));

        await tree.UpdateSubCategoryAsync(android.Id, Node("اندروید", "android-phones"));
        Assert.Contains(("/fa/c/mobile/android", "/fa/c/mobile/android-phones"), await RedirectsAsync());
        // One hop: the address from before the category's rename points at the final one too.
        Assert.Contains(("/fa/c/phones/android", "/fa/c/mobile/android-phones"), await RedirectsAsync());
    }

    [Fact]
    public async Task Only_published_content_leaves_redirects_and_a_kind_change_moves_it()
    {
        await using var db = Database.CreateContext();
        var content = Content(db);
        var draft = (await content.CreateAsync(Text(ContentKind.Post, "draft", published: false))).Value;
        await content.UpdateAsync(draft.Id, Text(ContentKind.Post, "draft-2", published: false));
        Assert.Empty(await RedirectsAsync());

        var post = (await content.CreateAsync(Text(ContentKind.Post, "shipping"))).Value;
        await content.UpdateAsync(post.Id, Text(ContentKind.Page, "shipping"));

        Assert.Contains(("/fa/blog/shipping", "/fa/shipping"), await RedirectsAsync());
        Assert.Contains(("/en/blog/shipping", "/en/shipping"), await RedirectsAsync());
    }
}
