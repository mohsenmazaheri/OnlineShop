using System.Text;
using System.Text.Json;
using OnlineShop.Api.Common;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Feeds;

namespace OnlineShop.Api.Endpoints;

/// <summary>
/// Product feeds for shopping and price-comparison services (Google Merchant Center, Meta, Torob, Emalls) and their
/// admin page. The feeds are public (they hold what the product pages show) and left out of the OpenAPI description:
/// services read them in their own formats, never the storefront.
/// </summary>
public static class FeedEndpoints
{
    public const string FeedRateLimitPolicy = "feeds";

    /// <summary>A call is a few parameters; nothing bigger is read.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    public static IEndpointRouteBuilder MapFeedEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/feeds/{key}/{locale}/{currency}.xml", async (string key, string locale, string currency, HttpContext http, ProductFeedService feeds, CancellationToken ct) =>
            {
                var result = await feeds.RespondAsync(key, FeedKind.File, FeedRequest.File(locale, currency), ct);
                // Services fetch a feed a few times a day; a proxy may keep it as long as the items are cached.
                if (result.Status == StatusCodes.Status200OK)
                    http.Response.Headers.CacheControl = $"public, max-age={(int)FeedItemCache.Lifetime.TotalSeconds}";
                return Send(result);
            })
            .RequireRateLimiting(FeedRateLimitPolicy)
            .ExcludeFromDescription()
            .WithName("GetProductFeed")
            .WithSummary("A shopping feed file (Google, Meta) in one language and currency.");

        app.MapPost("/api/v1/feeds/{key}", async (string key, HttpContext http, ProductFeedService feeds, CancellationToken ct) =>
                Send(await feeds.RespondAsync(key, FeedKind.Api, await ReadAsync(http.Request, ct), ct)))
            .RequireRateLimiting(FeedRateLimitPolicy)
            .ExcludeFromDescription()
            .WithName("CallProductFeed")
            .WithSummary("A price-comparison service (Torob, Emalls) reads products page by page.");

        app.MapGet("/api/v1/admin/feeds", async (FeedAdminService admin, CancellationToken ct) => TypedResults.Ok(await admin.ListAsync(ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.SettingsManage))
            .WithTags("Admin: feeds")
            .WithName("ListProductFeeds")
            .WithSummary("The product feeds, whether each is on and can be served, and the addresses to give each service.");

        app.MapPut("/api/v1/admin/feeds", async (SaveFeedsRequest request, FeedAdminService admin, CancellationToken ct) =>
                (await admin.SaveAsync(request, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.SettingsManage))
            .WithTags("Admin: feeds")
            .WithName("SaveProductFeeds")
            .WithSummary("Turn the listed feeds off and all others on.")
            .Produces<IReadOnlyList<FeedView>>();

        return app;
    }

    private static IResult Send(FeedResult result) => Results.Text(result.Body, result.ContentType, Encoding.UTF8, result.Status);

    /// <summary>
    /// The call as the feed sees it: query string, then a form or the top-level values of a JSON body (services send
    /// the same names in different ways), the raw body and the headers.
    /// </summary>
    internal static async Task<FeedRequest> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in request.Query)
            parameters[name] = value.ToString();

        string? body = null;
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(cancellationToken);
            foreach (var (name, value) in form)
                parameters[name] = value.ToString();
        }
        else if (request.ContentLength is null or <= MaxBodyBytes)
        {
            using var reader = new StreamReader(request.Body, Encoding.UTF8);
            var buffer = new char[MaxBodyBytes + 1];
            var read = await reader.ReadBlockAsync(buffer.AsMemory(), cancellationToken);
            body = read > MaxBodyBytes ? null : new string(buffer, 0, read);
            foreach (var (name, value) in JsonValues(body))
                parameters[name] = value;
        }

        var headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        return new FeedRequest(null, null, parameters, body, headers);
    }

    private static List<KeyValuePair<string, string>> JsonValues(string? body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.TrimStart()[0] != '{')
            return [];
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.EnumerateObject()
                .Where(p => p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                .Select(p => KeyValuePair.Create(p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText()))
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
