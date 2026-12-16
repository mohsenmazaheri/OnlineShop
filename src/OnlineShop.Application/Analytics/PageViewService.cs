using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Analytics;

namespace OnlineShop.Application.Analytics;

/// <summary>
/// A page view the storefront reports from the browser. <paramref name="Landing"/>: the first page of this browser
/// tab's visit (a full page load, not a navigation inside the shop); <paramref name="Referrer"/>: where it came from.
/// </summary>
public sealed record PageViewRequest(string Path, string? Referrer, bool Landing);

/// <summary>Adds one view (and maybe a visit) to a day's counter atomically, many requests at once.</summary>
public interface IVisitCounter
{
    Task AddAsync(DateOnly day, string kind, string target, bool visit, CancellationToken cancellationToken = default);
}

/// <summary>
/// Counts page views into <see cref="VisitCount"/> per shop day: no cookie, address or browser is stored. Bots, staff
/// and account pages are not counted. A visit is a landing view that came from outside the shop (or directly).
/// </summary>
public sealed partial class PageViewService(IVisitCounter counter, StoreTime time, IOptions<StoreOptions> store)
{
    /// <summary>Pages that are personal or not part of the shop window.</summary>
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase) { "account", "admin", "order", "api", "_next" };

    /// <summary>Counts the view; false when it is not counted (bot, unknown page).</summary>
    public async Task<bool> RecordAsync(PageViewRequest request, string? userAgent, string shopHost, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(userAgent) || Bot().IsMatch(userAgent)) return false;
        var page = PageTarget(request.Path, store.Value.LocaleList);
        if (page is null) return false;

        var referrer = ReferrerHost(request.Referrer);
        var external = referrer is not null && !SameSite(referrer, shopHost);
        var visit = request.Landing && (referrer is null || external);
        var day = time.Today;
        await counter.AddAsync(day, VisitKinds.Page, page, visit, cancellationToken);
        if (visit && external) await counter.AddAsync(day, VisitKinds.Referrer, referrer!, true, cancellationToken);
        return true;
    }

    /// <summary>
    /// The page's counter name: the path without language, query and slug ("/" home, "p/1006" a product, "c/phones" a
    /// category); null for a path that is not a storefront page.
    /// </summary>
    public static string? PageTarget(string? path, IReadOnlyCollection<string> locales)
    {
        ArgumentNullException.ThrowIfNull(locales);
        if (string.IsNullOrEmpty(path) || path[0] != '/' || path.Length > 1000) return null;
        var clean = path.Split('?', '#')[0];
        var parts = clean.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || !locales.Contains(parts[0], StringComparer.Ordinal)) return null;
        if (parts.Length == 1) return "/";
        if (Excluded.Contains(parts[1])) return null;
        if (parts[1] == "p") return parts.Length >= 3 && long.TryParse(parts[2], out var number) && number > 0 ? $"p/{number}" : null;
        var target = string.Join('/', parts.Skip(1)).ToLowerInvariant();
        return target.Length <= VisitCount.TargetMaxLength ? target : null;
    }

    /// <summary>The referring site's host (lower case, without "www."), or null.</summary>
    public static string? ReferrerHost(string? referrer)
    {
        if (!Uri.TryCreate(referrer, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        return host.Length is > 0 and <= 100 ? host : null;
    }

    private static bool SameSite(string referrer, string shopHost) =>
        string.Equals(referrer, ReferrerHost($"https://{shopHost}/"), StringComparison.Ordinal);

    [GeneratedRegex("bot|crawl|spider|slurp|headless|lighthouse|facebookexternalhit|preview|monitor|curl|wget|python|java/", RegexOptions.IgnoreCase)]
    private static partial Regex Bot();
}
