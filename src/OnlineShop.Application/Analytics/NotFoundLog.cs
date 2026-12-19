using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Analytics;

namespace OnlineShop.Application.Analytics;

/// <summary>A "not found" page the storefront showed, reported by the browser.</summary>
public sealed record NotFoundRequest(string Path, string? Referrer);

/// <summary>Adds one hit to an address atomically; a new address only while the log holds fewer than the cap.</summary>
public interface INotFoundCounter
{
    Task AddAsync(string path, string? referrer, DateTime now, int cap, CancellationToken cancellationToken = default);
}

public sealed record NotFoundRow(string Path, long Hits, DateTime FirstSeenUtc, DateTime LastSeenUtc, string? LastReferrer, bool HasRedirect);

/// <summary>
/// The 404 report: addresses that answered "not found", most hit first, and whether a redirect now covers them.
/// Cookieless and without visitor data; at most <see cref="Cap"/> addresses, unseen ones go after <see cref="KeepDays"/>.
/// </summary>
public sealed partial class NotFoundLog(INotFoundCounter counter, IApplicationDbContext db, TimeProvider clock)
{
    public const int Cap = 5000;
    public const int KeepDays = 90;
    public const int ListCount = 200;

    /// <summary>Counts a 404 reported by the storefront; bots and unusable paths are ignored (false).</summary>
    public async Task<bool> RecordAsync(NotFoundRequest request, string? userAgent, string shopHost, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(userAgent) || Bot().IsMatch(userAgent)) return false;
        var path = CleanPath(request.Path);
        if (path is null) return false;
        await counter.AddAsync(path, CleanReferrer(request.Referrer, shopHost), clock.GetUtcNow().UtcDateTime, Cap, cancellationToken);
        return true;
    }

    /// <summary>The most hit addresses, each marked when a redirect already covers it.</summary>
    public async Task<IReadOnlyList<NotFoundRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.NotFoundHits.AsNoTracking().OrderByDescending(h => h.Hits).ThenByDescending(h => h.LastSeenUtc).Take(ListCount)
            .Select(h => new { h.Path, h.Hits, h.FirstSeenUtc, h.LastSeenUtc, h.LastReferrer })
            .ToListAsync(cancellationToken);
        var paths = rows.Select(r => r.Path).ToList();
        var covered = await db.Redirects.AsNoTracking().Where(r => paths.Contains(r.FromPath)).Select(r => r.FromPath).ToListAsync(cancellationToken);
        return rows.Select(r => new NotFoundRow(r.Path, r.Hits, r.FirstSeenUtc, r.LastSeenUtc, r.LastReferrer, covered.Contains(r.Path))).ToList();
    }

    /// <summary>Forgets an address (fixed, or not worth fixing); it comes back if it is hit again.</summary>
    public Task<int> DeleteAsync(string path, CancellationToken cancellationToken = default) =>
        db.NotFoundHits.Where(h => h.Path == path).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Drops addresses nobody reached for <see cref="KeepDays"/> days.</summary>
    public Task<int> PruneAsync(CancellationToken cancellationToken = default)
    {
        var before = clock.GetUtcNow().UtcDateTime.AddDays(-KeepDays);
        return db.NotFoundHits.Where(h => h.LastSeenUtc < before).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// The address as redirects store it: decoded, without query, fragment and trailing slash; null for what is not a
    /// page of the shop (the API, Next.js files) or is too long.
    /// </summary>
    public static string? CleanPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/' || path.StartsWith("//", StringComparison.Ordinal) || path.Length > 2000) return null;
        var clean = path.Split('?', '#')[0];
        try
        {
            clean = Uri.UnescapeDataString(clean);
        }
        catch (UriFormatException)
        {
            return null;
        }
        if (clean.Length > 1) clean = clean.TrimEnd('/');
        if (clean.Length is 0 or > NotFoundHit.PathMaxLength || clean.Any(char.IsControl)) return null;
        if (clean == "/api" || clean.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("/_next/", StringComparison.Ordinal)) return null;
        return clean;
    }

    /// <summary>The shop page that linked here (its clean path), or only the other site's host.</summary>
    public static string? CleanReferrer(string? referrer, string shopHost)
    {
        if (!Uri.TryCreate(referrer, UriKind.Absolute, out var uri)) return null;
        var host = PageViewService.ReferrerHost(referrer);
        if (host is null) return null;
        return host == PageViewService.ReferrerHost($"https://{shopHost}/") ? CleanPath(uri.PathAndQuery) : host;
    }

    [GeneratedRegex("bot|crawl|spider|slurp|headless|lighthouse|facebookexternalhit|preview|monitor|curl|wget|python|java/", RegexOptions.IgnoreCase)]
    private static partial Regex Bot();
}
