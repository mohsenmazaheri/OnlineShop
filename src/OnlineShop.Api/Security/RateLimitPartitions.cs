using System.Net;
using System.Net.Sockets;

namespace OnlineShop.Api.Security;

/// <summary>
/// Which client a request counts against in the global rate limit. Visitors always reach the API through the web
/// server, which forwards their address (<c>X-Forwarded-For</c>, applied by the forwarded-headers middleware): they are
/// limited one by one. The web server's own requests while it renders pages carry no forwarded address; they serve
/// every visitor at once, so they must not share one visitor's allowance (a crawler or a sale would otherwise empty
/// it and every page would say "the shop is unavailable"). They are let through, but only from a loopback or private
/// address: a client on the internet that leaves the header out is still limited by its own address.
/// </summary>
public static class RateLimitPartitions
{
    /// <summary>The unlimited partition of the web server's own requests.</summary>
    public const string Internal = "internal";

    /// <summary>The client to limit, or <c>null</c> for the web server's own (unforwarded, private-network) requests.</summary>
    public static string? GlobalKey(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var headers = context.Request.Headers;
        var forwarded = headers.ContainsKey("X-Forwarded-For") || headers.ContainsKey("X-Original-For");
        var remote = context.Connection.RemoteIpAddress;
        if (!forwarded && remote is not null && IsPrivate(remote))
            return null;
        return remote?.ToString() ?? "unknown";
    }

    /// <summary>
    /// The client of the account policy: a signed-in user by account (<c>user:{id}</c>), anyone else by address
    /// (<c>ip:{address}</c>). Needs the rate limiter after authentication.
    /// </summary>
    public static string AuthKey(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var userId = context.User.Identity?.IsAuthenticated == true
            ? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            : null;
        return userId is not null ? "user:" + userId : "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }

    /// <summary>Loopback, private (RFC 1918, unique local) and link-local addresses: the host or its private network.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address))
            return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6UniqueLocal || address.IsIPv6LinkLocal;

        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }
}
