using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Seo;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Application;

public sealed class TitleReportTests : DemoCatalogTestBase
{
    [Fact]
    public async Task Long_product_titles_are_listed_per_indexed_language_with_the_shop_name()
    {
        await SeedDemoAsync();
        var shop = new StoreOptions { Locales = Store.Locales, DefaultLocale = "fa", Currency = "EUR", Name = "Shop" };
        long meta, english, hidden, untranslated;
        await using (var setup = Database.CreateContext())
        {
            var products = await setup.Products.Include(p => p.Translations).Where(p => p.IsPublished).OrderBy(p => p.PublicNumber).Take(4).ToListAsync();
            products[0].MetaTitle = new string('a', 70);
            products[1].Translations.Single(t => t.Locale == "en").MetaTitle = new string('b', 60);
            products[2].MetaTitle = new string('c', 80);
            products[2].IsPublished = false;
            var armenian = products[3].Translations.Single(t => t.Locale == "hy");
            armenian.Name = "";
            armenian.MetaTitle = new string('d', 90);
            await setup.SaveChangesAsync();
            (meta, english, hidden, untranslated) = (products[0].PublicNumber, products[1].PublicNumber, products[2].PublicNumber, products[3].PublicNumber);
        }

        await using var db = Database.CreateContext();
        var report = await new TitleReportService(db, TestStoreSettings.For(shop), Options.Create(shop)).LongTitlesAsync();

        Assert.Equal(TitleReportService.Limit, report.Limit);
        Assert.Equal(report.Total, report.Items.Count);
        Assert.Contains(new LongTitle(meta, "fa", new string('a', 70) + " | Shop", 77), report.Items);
        Assert.Contains(new LongTitle(english, "en", new string('b', 60) + " | Shop", 67), report.Items);
        Assert.DoesNotContain(report.Items, t => t.Number == hidden);
        Assert.DoesNotContain(report.Items, t => t.Number == untranslated && t.Locale == "hy");
        Assert.All(report.Items, t => Assert.True(t.Length > TitleReportService.Limit));
        Assert.Equal(report.Items.OrderByDescending(t => t.Length).Select(t => t.Length), report.Items.Select(t => t.Length));
    }
}
