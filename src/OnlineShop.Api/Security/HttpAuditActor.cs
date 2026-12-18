using System.Security.Claims;
using OnlineShop.Application.Audit;

namespace OnlineShop.Api.Security;

/// <summary>
/// The signed-in user of a request under /api/v1/admin (those endpoints all require a staff permission), and the
/// request itself. Anything else (storefront, account pages, webhooks, workers) is not a back-office change.
/// </summary>
public sealed class HttpAuditActor(IHttpContextAccessor accessor) : IAuditActor
{
    public string? StaffUserId => accessor.HttpContext is { } context && IsAdmin(context) && context.User is { Identity.IsAuthenticated: true } user
        ? user.FindFirstValue(ClaimTypes.NameIdentifier)
        : null;

    public string? Request
    {
        get
        {
            if (accessor.HttpContext is not { } context) return null;
            var text = $"{context.Request.Method} {context.Request.Path}";
            return text.Length > 300 ? text[..300] : text;
        }
    }

    /// <summary>True for back-office requests (path under <c>/api/v1/admin</c>).</summary>
    public static bool IsAdmin(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Path.StartsWithSegments("/api/v1/admin", StringComparison.OrdinalIgnoreCase);
    }
}
