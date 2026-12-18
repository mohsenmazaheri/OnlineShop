using FluentValidation;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Settings;

namespace OnlineShop.Application.Settings;

/// <summary>Error codes of the trust seals page (translated by the web app under <c>admin.settingsErrors</c>).</summary>
public static class TrustBadgeErrors
{
    public const string TooMany = "settings.badges_too_many";
    public const string NameRequired = "settings.badge_name_required";
    public const string LinkInvalid = "settings.badge_link_invalid";
    public const string ImageInvalid = "settings.badge_image_invalid";
}

/// <summary>A trust seal as the storefront shows it and the admin edits it.</summary>
public sealed record TrustBadgeView(string Name, string LinkUrl, string ImageUrl);

/// <summary>The whole list, in the order to show it (saving replaces the list).</summary>
public sealed record SaveTrustBadgesRequest(IReadOnlyList<TrustBadgeView> Badges);

/// <summary>
/// Which addresses a seal may use: https only; the image only from a known issuer's host (the storefront's CSP allows
/// exactly these, in apps/web/src/lib/security/headers.ts), the link to that issuer too.
/// </summary>
public static class TrustBadgeRules
{
    /// <summary>Iranian e-commerce seals (eNamad) and the national registry (Samandehi).</summary>
    public static IReadOnlyList<string> Hosts { get; } = ["trustseal.enamad.ir", "logo.samandehi.ir"];

    public static bool IsAllowed(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && uri.IsDefaultPort
        && Hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)
        && url!.Length <= TrustBadge.UrlMaxLength;
}

public sealed class SaveTrustBadgesRequestValidator : AbstractValidator<SaveTrustBadgesRequest>
{
    public SaveTrustBadgesRequestValidator()
    {
        RuleFor(r => r.Badges).NotNull().Must(b => b is null || b.Count <= TrustBadge.MaxCount).WithErrorCode(TrustBadgeErrors.TooMany);
        RuleForEach(r => r.Badges).ChildRules(badge =>
        {
            badge.RuleFor(b => b.Name).Must(n => !string.IsNullOrWhiteSpace(n) && n.Trim().Length <= TrustBadge.NameMaxLength)
                .WithErrorCode(TrustBadgeErrors.NameRequired);
            badge.RuleFor(b => b.LinkUrl).Must(TrustBadgeRules.IsAllowed).WithErrorCode(TrustBadgeErrors.LinkInvalid);
            badge.RuleFor(b => b.ImageUrl).Must(TrustBadgeRules.IsAllowed).WithErrorCode(TrustBadgeErrors.ImageInvalid);
        });
    }
}

/// <summary>Reads and replaces the shop's trust seals.</summary>
public sealed class TrustBadgeService(IApplicationDbContext db)
{
    public async Task<IReadOnlyList<TrustBadgeView>> ListAsync(CancellationToken cancellationToken = default) =>
        await db.TrustBadges.AsNoTracking()
            .OrderBy(b => b.SortOrder).ThenBy(b => b.CreatedUtc)
            .Select(b => new TrustBadgeView(b.Name, b.LinkUrl, b.ImageUrl))
            .ToListAsync(cancellationToken);

    /// <summary>Replaces the whole list of seals, in the given order.</summary>
    public async Task<IReadOnlyList<TrustBadgeView>> SaveAsync(SaveTrustBadgesRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var old = await db.TrustBadges.ToListAsync(cancellationToken);
        db.TrustBadges.RemoveRange(old);
        var order = 0;
        foreach (var badge in request.Badges)
            db.TrustBadges.Add(new TrustBadge { Name = badge.Name.Trim(), LinkUrl = badge.LinkUrl.Trim(), ImageUrl = badge.ImageUrl.Trim(), SortOrder = order++ });
        await db.SaveChangesAsync(cancellationToken);
        return await ListAsync(cancellationToken);
    }
}
