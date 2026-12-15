using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Dashboard;

namespace OnlineShop.Api.Endpoints;

/// <summary>The admin start page's figures; each part needs its own permission, at least one is required.</summary>
public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/admin/dashboard", async Task<IResult> (ClaimsPrincipal user, IAuthorizationService authorization, DashboardService dashboard, CancellationToken ct) =>
            {
                // The same checks as the part's own pages (roles, and two-step sign-in when staff must use it).
                var permissions = new HashSet<string>(StringComparer.Ordinal);
                foreach (var part in DashboardService.Parts)
                {
                    if ((await authorization.AuthorizeAsync(user, Permissions.Policy(part))).Succeeded)
                        permissions.Add(part);
                }
                if (permissions.Count == 0) return TypedResults.Forbid();
                return TypedResults.Ok(await dashboard.GetAsync(permissions, ct));
            })
            .RequireAuthorization()
            .WithTags("Admin: dashboard")
            .WithName("GetDashboard")
            .WithSummary("Sales, orders waiting for action, stock warnings and pending reviews; parts without permission are null.")
            .Produces<DashboardView>()
            .ProducesProblem(StatusCodes.Status403Forbidden);
        return app;
    }
}
