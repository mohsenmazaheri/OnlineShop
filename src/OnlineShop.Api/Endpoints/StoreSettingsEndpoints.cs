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

        return app;
    }
}
