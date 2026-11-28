using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;

namespace OnlineShop.Api.Security;

/// <summary>
/// CSRF defense for cookie-authenticated requests. Browsers always send <c>Origin</c> on cross-site
/// POST/PUT/PATCH/DELETE; such a request is rejected unless it comes from the storefront's own origin.
/// Requests without <c>Origin</c> come from non-browser clients (the web app's server, scripts), which carry no
/// ambient browser cookies, so they cannot be used for CSRF. Works together with SameSite=Lax cookies. Payment
/// gateways' return address is let through: banks post it from their own site, and it acts only on what the gateway
/// confirms on the server.
/// </summary>
public sealed class OriginCheckMiddleware(RequestDelegate next, IOptions<StoreOptions> store)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (IsUnsafe(context.Request.Method)
            && !Endpoints.PaymentEndpoints.IsGatewayReturn(context.Request.Path)
            && context.Request.Headers.Origin is { Count: > 0 } origin
            && !IsAllowed(origin.ToString(), store.Value.PublicOrigin))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return context.Response.WriteAsJsonAsync(
                new { title = "Cross-site request rejected.", code = "security.origin_rejected" },
                context.RequestAborted);
        }

        return next(context);
    }

    internal static bool IsUnsafe(string method) =>
        !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method));

    internal static bool IsAllowed(string origin, string allowedOrigin) =>
        string.Equals(origin.TrimEnd('/'), allowedOrigin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
