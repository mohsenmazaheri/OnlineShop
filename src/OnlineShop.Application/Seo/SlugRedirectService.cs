using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Seo;

namespace OnlineShop.Application.Seo;

/// <summary>The storefront addresses of one item, one per shop language (and per child where the address nests).</summary>
public static class PublicAddresses
{
    /// <summary>The slug each shop language's address uses: its own translation's, else the default language's.</summary>
    public static Dictionary<string, string> Slugs(IEnumerable<string> locales, string slug, IEnumerable<(string Locale, string? Slug)> translations)
    {
        var translated = translations.Where(t => !string.IsNullOrEmpty(t.Slug)).ToDictionary(t => t.Locale, t => t.Slug!, StringComparer.Ordinal);
        return locales.ToDictionary(l => l, l => translated.GetValueOrDefault(l, slug), StringComparer.Ordinal);
    }

    /// <summary>One address per language, e.g. <c>/fa/b/{slug}</c> from <c>(l, s) =&gt; $"/{l}/b/{s}"</c>.</summary>
    public static Dictionary<string, string> Of(IReadOnlyDictionary<string, string> slugs, Func<string, string, string> path) =>
        slugs.ToDictionary(s => s.Key, s => path(s.Key, s.Value), StringComparer.Ordinal);
}

/// <summary>
/// Keeps old storefront addresses working when an item's address changes (a category, subcategory, brand, landing
/// page, post or page gets another slug): a public URL never changes without a 301. The admin services take the item's
/// addresses before and after the change (<see cref="PublicAddresses"/>, keyed so the same address pairs up) and call
/// <see cref="TrackAsync"/> before saving, so the redirects are saved with the change. One hop only: older redirects
/// to the moved address now point straight at the new one. An address in use again (the old slug taken back, or by
/// another item) loses its redirect, which would otherwise hide the page.
/// </summary>
public sealed class SlugRedirectService(IApplicationDbContext db)
{
    /// <param name="before">The addresses that were public before the change (empty for a new or unpublished item).</param>
    /// <param name="after">The addresses public after it (empty when the item is not public).</param>
    public async Task TrackAsync(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var live = after.Values.Select(RedirectPaths.NormalizeFrom).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var moves = before
            .Select(b => (From: RedirectPaths.NormalizeFrom(b.Value), To: after.TryGetValue(b.Key, out var to) ? RedirectPaths.NormalizeFrom(to) : null))
            .Where(m => m.From is not null && m.To is not null && m.From != m.To && !live.Contains(m.From))
            .Select(m => (From: m.From!, To: m.To!))
            .DistinctBy(m => m.From)
            .ToList();
        if (moves.Count == 0 && live.Count == 0)
            return;

        var froms = moves.Select(m => m.From).ToList();
        var paths = froms.Concat(live).Distinct(StringComparer.Ordinal).ToList();
        var rows = await db.Redirects
            .Where(r => paths.Contains(r.FromPath) || (r.ToPath != null && froms.Contains(r.ToPath)))
            .ToListAsync(cancellationToken);

        foreach (var row in rows.Where(r => live.Contains(r.FromPath)).ToList())
        {
            db.Redirects.Remove(row);
            rows.Remove(row);
        }
        foreach (var (from, to) in moves)
        {
            foreach (var row in rows.Where(r => r.ToPath == from))
                row.ToPath = to;
            if (rows.FirstOrDefault(r => r.FromPath == from) is { } existing)
            {
                (existing.ToPath, existing.Kind) = (to, RedirectKind.Permanent);
                continue;
            }
            var added = new Redirect { FromPath = from, ToPath = to, Kind = RedirectKind.Permanent };
            db.Redirects.Add(added);
            rows.Add(added);
        }
    }
}
