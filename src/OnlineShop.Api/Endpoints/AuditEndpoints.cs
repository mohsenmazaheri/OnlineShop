using OnlineShop.Application.Audit;
using OnlineShop.Application.Authorization;
using OnlineShop.Domain.Audit;

namespace OnlineShop.Api.Endpoints;

/// <summary>The back-office audit log: who changed what and when (staff.manage, like the staff log).</summary>
public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/admin/audit", async (DateOnly? from, DateOnly? to, string? actor, string? entity, AuditAction? action, string? q, int? page,
                AuditLogService audit, CancellationToken ct) =>
                TypedResults.Ok(await audit.ListAsync(new AuditQuery(from, to, actor, entity, action, q, page ?? 1), ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.StaffManage))
            .WithTags("Admin: audit")
            .WithName("ListAuditEntries")
            .WithSummary("Changes staff made in the back office, newest first, by days, person, kind of item, action or text.");
        return app;
    }
}
