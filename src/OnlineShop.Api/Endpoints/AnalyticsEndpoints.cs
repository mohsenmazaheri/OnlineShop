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

        app.MapPost("/api/v1/analytics/not-found", async (NotFoundRequest request, HttpContext http, NotFoundLog log, IOptions<StoreOptions> store, CancellationToken ct) =>
            {
                await log.RecordAsync(request, http.Request.Headers.UserAgent.ToString(), new Uri(store.Value.PublicUrl).Host, ct);
                return TypedResults.NoContent();
            })
            .RequireRateLimiting(ViewRateLimitPolicy)
            .WithTags("Analytics")
            .WithName("RecordNotFound")
            .WithSummary("Count a storefront address that answered not found (for the 404 report; no visitor data).");

        app.MapGet("/api/v1/admin/analytics/channels", async (DateOnly? from, DateOnly? to, bool? firstTouch, MarketingReportService reports, CancellationToken ct) =>
                (await reports.ChannelsAsync(from, to, firstTouch ?? false, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.ReportsView))
            .WithTags("Admin: analytics")
            .WithName("GetChannelReport")
            .WithSummary("Orders and paid sales per channel and campaign (last touch, or first with firstTouch=true).")
            .Produces<ChannelReport>();

        app.MapGet("/api/v1/admin/analytics/search", async (string? locale, MarketingReportService reports, CancellationToken ct) =>
                TypedResults.Ok(await reports.SearchTermsAsync(locale, ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.ReportsView))
            .WithTags("Admin: analytics")
            .WithName("GetSearchTermsReport")
            .WithSummary("The most searched phrases and those that found nothing.");

        app.MapGet("/api/v1/admin/analytics/not-found", async (NotFoundLog log, CancellationToken ct) => TypedResults.Ok(await log.ListAsync(ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.ReportsView))
            .WithTags("Admin: analytics")
            .WithName("ListNotFound")
            .WithSummary("Addresses that answered not found, most hit first, and whether a redirect covers them.");

        app.MapDelete("/api/v1/admin/analytics/not-found", async (string path, NotFoundLog log, CancellationToken ct) =>
            {
                await log.DeleteAsync(path, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Policy(Permissions.CatalogManage))
            .WithTags("Admin: analytics")
            .WithName("DeleteNotFound")
            .WithSummary("Forget an address in the 404 report (it returns when hit again).");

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
