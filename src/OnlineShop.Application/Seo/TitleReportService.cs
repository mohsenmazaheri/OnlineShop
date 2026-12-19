using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Seo;

/// <summary>A product page whose title search results would cut: the title as the page writes it, in one language.</summary>
public sealed record LongTitle(long Number, string Locale, string Title, int Length);

/// <summary>The longest titles first (at most <see cref="TitleReportService.MaxItems"/>) and how many there are.</summary>
public sealed record LongTitleReport(int Limit, int Total, IReadOnlyList<LongTitle> Items);

/// <summary>
/// Product pages whose title is longer than search results show (docs/SEO-MARKETING.md §4), so the admin finds them
/// without opening every product. The title is what the page writes: the meta title, else the name, in each language the
/// product is translated into (untranslated languages are not indexed), plus " | {shop}" from the layout.
/// </summary>
public sealed class TitleReportService(IApplicationDbContext db, IStoreSettings settings, IOptions<StoreOptions> store)
{
    /// <summary>The characters search results usually show (the product editor's warning, web <c>titleLimit</c>).</summary>
    public const int Limit = 60;

    public const int MaxItems = 100;

    /// <summary>
    /// Published products whose search-result title, with the shop name appended, is longer than <see cref="Limit"/>
    /// characters, per indexed language.
    /// </summary>
    public async Task<LongTitleReport> LongTitlesAsync(CancellationToken cancellationToken = default)
    {
        var options = store.Value;
        var suffix = string.IsNullOrEmpty(settings.Name) ? "" : $" | {settings.Name}";
        var products = await db.Products.AsNoTracking().Where(p => p.IsPublished)
            .Select(p => new TitleSource(p.PublicNumber, options.DefaultLocale, p.Name, p.MetaTitle))
            .ToListAsync(cancellationToken);
        var translations = await db.Products.AsNoTracking().Where(p => p.IsPublished)
            .SelectMany(p => p.Translations, (p, t) => new TitleSource(p.PublicNumber, t.Locale, t.Name, t.MetaTitle))
            .ToListAsync(cancellationToken);
        var titles = products
            .Concat(translations.Where(t => t.Locale != options.DefaultLocale && !string.IsNullOrWhiteSpace(t.Name)
                && options.LocaleList.Contains(t.Locale, StringComparer.Ordinal)))
            .Select(t =>
            {
                var title = (string.IsNullOrWhiteSpace(t.MetaTitle) ? t.Name : t.MetaTitle).Trim() + suffix;
                return new LongTitle(t.Number, t.Locale, title, title.Length);
            })
            .Where(t => t.Length > Limit)
            .OrderByDescending(t => t.Length).ThenBy(t => t.Number).ThenBy(t => t.Locale, StringComparer.Ordinal)
            .ToList();
        return new LongTitleReport(Limit, titles.Count, titles.Take(MaxItems).ToList());
    }

    private sealed record TitleSource(long Number, string Locale, string Name, string? MetaTitle);
}
