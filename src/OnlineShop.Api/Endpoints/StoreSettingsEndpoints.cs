using OnlineShop.Api.Common;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Settings;

namespace OnlineShop.Api.Endpoints;

/// <summary>
/// The shop's own settings: name and contact details, time zone, sign-in methods, payment gateways and SMS. Switches
/// only turn off what the deployment configured; keys stay in the configuration.
/// </summary>
public static class StoreSettingsEndpoints
{
    public static IEndpointRouteBuilder MapStoreSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/v1/admin/settings").WithTags("Admin: settings")
            .RequireAuthorization(Permissions.Policy(Permissions.SettingsManage));

        admin.MapGet("/", async (StoreSettingsService settings, CancellationToken ct) => TypedResults.Ok(await settings.GetAsync(ct)))
            .WithName("GetStoreSettings")
            .WithSummary("The shop's settings and which sign-in methods, gateways and SMS the deployment offers.");

        admin.MapPut("/", async (SaveStoreSettingsRequest request, StoreSettingsService settings, CancellationToken ct) =>
                TypedResults.Ok(await settings.SaveAsync(request, ct)))
            .Validate<SaveStoreSettingsRequest>()
            .WithName("SaveStoreSettings")
            .WithSummary("Change the shop's settings; in effect at once.");

        admin.MapGet("/tags", async (StoreSettingsService settings, CancellationToken ct) => TypedResults.Ok(await settings.GetTagsAsync(ct)))
            .WithName("GetMarketingTags")
            .WithSummary("The marketing tags (GTM, GA4, Meta Pixel, Matomo) the storefront loads after consent.");

        admin.MapPut("/tags", async (MarketingTags request, StoreSettingsService settings, CancellationToken ct) =>
                TypedResults.Ok(await settings.SaveTagsAsync(request, ct)))
            .Validate<MarketingTags>()
            .WithName("SaveMarketingTags")
            .WithSummary("Change the marketing tags; in effect at once (empty = off).");

        admin.MapGet("/verification", async (StoreSettingsService settings, CancellationToken ct) => TypedResults.Ok(await settings.GetVerificationAsync(ct)))
            .WithName("GetSiteVerification")
            .WithSummary("The Google Search Console and Bing Webmaster Tools verification codes every storefront page carries.");

        admin.MapPut("/verification", async (SiteVerification request, StoreSettingsService settings, CancellationToken ct) =>
                TypedResults.Ok(await settings.SaveVerificationAsync(request, ct)))
            .Validate<SiteVerification>()
            .WithName("SaveSiteVerification")
            .WithSummary("Change the site verification codes (a pasted meta tag is reduced to its code); in effect at once (empty = none).");

        admin.MapGet("/badges", async (TrustBadgeService badges, CancellationToken ct) => TypedResults.Ok(await badges.ListAsync(ct)))
            .WithName("GetTrustBadges")
            .WithSummary("The trust seals shown in the storefront's footer.");

        admin.MapPut("/badges", async (SaveTrustBadgesRequest request, TrustBadgeService badges, CancellationToken ct) =>
                TypedResults.Ok(await badges.SaveAsync(request, ct)))
            .Validate<SaveTrustBadgesRequest>()
            .WithName("SaveTrustBadges")
            .WithSummary("Replace the trust seals (eNamad, Samandehi: images only from the issuer's own server).");

        return app;
    }
}
