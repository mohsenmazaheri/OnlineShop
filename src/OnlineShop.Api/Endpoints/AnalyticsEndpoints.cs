using Microsoft.Extensions.Options;
using OnlineShop.Api.Common;
using OnlineShop.Application.Analytics;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Common;

namespace OnlineShop.Api.Endpoints;

/// <summary>The shop's own visit statistics: the storefront reports page views, staff read the report.</summary>
public static class AnalyticsEndpoints
{
    public const string ViewRateLimitPolicy = "analytics";

    public static IEndpointRouteBuilder MapAnalyticsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/analytics/views", async (PageViewRequest request, HttpContext http, PageViewService views, IOptions<StoreOptions> store, CancellationToken ct) =>
            {
                var shopHost = new Uri(store.Value.PublicUrl).Host;
                await views.RecordAsync(request, http.Request.Headers.UserAgent.ToString(), shopHost, ct);
                // The same answer whether counted or not: the browser has nothing to do with it.
                return TypedResults.NoContent();
            })
            .RequireRateLimiting(ViewRateLimitPolicy)
            .WithTags("Analytics")
            .WithName("RecordPageView")
            .WithSummary("Count a storefront page view (no cookie, address or browser is stored).");

        app.MapGet("/api/v1/admin/analytics", async (DateOnly? from, DateOnly? to, AnalyticsReportService reports, CancellationToken ct) =>
                (await reports.GetAsync(from, to, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.ReportsView))
            .WithTags("Admin: analytics")
            .WithName("GetAnalyticsReport")
            .WithSummary("Views, visits, orders, sales and conversion per shop day, with the top pages and referring sites.")
            .Produces<AnalyticsReport>();
        return app;
    }
}
