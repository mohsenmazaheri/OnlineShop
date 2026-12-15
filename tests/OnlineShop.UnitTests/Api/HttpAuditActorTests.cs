using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using OnlineShop.Api.Security;

namespace OnlineShop.UnitTests.Api;

public sealed class HttpAuditActorTests
{
    /// <summary>Its own context (HttpContextAccessor shares one through an AsyncLocal across instances).</summary>
    private sealed class Accessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private static Accessor Request(string method, string path, bool signedIn)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "staff-1")], signedIn ? "cookie" : null)),
        };
        context.Request.Method = method;
        context.Request.Path = path;
        return new Accessor { HttpContext = context };
    }

    [Fact]
    public void Only_signed_in_admin_requests_have_an_actor()
    {
        var admin = new HttpAuditActor(Request("PUT", "/api/v1/admin/catalog/categories/1", signedIn: true));
        Assert.Equal(("staff-1", "PUT /api/v1/admin/catalog/categories/1"), (admin.StaffUserId, admin.Request));

        Assert.Null(new HttpAuditActor(Request("POST", "/api/v1/cart/items", signedIn: true)).StaffUserId);
        Assert.Null(new HttpAuditActor(Request("POST", "/api/v1/administrator", signedIn: true)).StaffUserId);
        Assert.Null(new HttpAuditActor(Request("PUT", "/api/v1/admin/catalog", signedIn: false)).StaffUserId);
        Assert.Null(new HttpAuditActor(new Accessor()).StaffUserId);
        Assert.Null(new HttpAuditActor(new Accessor()).Request);
        Assert.Equal(300, new HttpAuditActor(Request("GET", "/api/v1/admin/" + new string('x', 400), signedIn: true)).Request!.Length);
    }
}
