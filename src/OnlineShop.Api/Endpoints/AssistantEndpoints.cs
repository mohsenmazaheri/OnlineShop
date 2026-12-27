using Microsoft.Extensions.Options;
using OnlineShop.Api.Common;
using OnlineShop.Api.Security;
using OnlineShop.Application.Assistant;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Common;

namespace OnlineShop.Api.Endpoints;

/// <summary>
/// The AI assistant: the customer's window (whose conversation it is comes only from the session or the guest's cookie,
/// never from an id) and the shop's panel: what was asked (customers.view) and its texts (settings.manage).
/// </summary>
public static class AssistantEndpoints
{
    public const string RateLimitPolicy = "assistant";

    /// <summary>The guest's conversation token (HttpOnly; stored only as a hash).</summary>
    public const string GuestCookie = "os_assistant";

    public static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/assistant").WithTags("AI assistant");
        group.MapGet("/", async (string? locale, HttpContext http, AssistantService assistant, IOptions<Application.Accounts.AuthOptions> auth, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                return (await assistant.GetAsync(await VisitorAsync(http, assistant, auth.Value, ct), locale, ct)).ToHttpResult();
            })
            .WithName("GetAssistant").WithSummary("The assistant's window: the greeting and the visitor's conversation of the last day.")
            .Produces<AssistantView>().ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/messages", async (AskAssistantRequest request, HttpContext http, AssistantService assistant, IHostApplicationLifetime life, TimeProvider clock,
            IOptions<Application.Accounts.AuthOptions> auth, CancellationToken ct) =>
            {
                var asked = await assistant.AskAsync(await VisitorAsync(http, assistant, auth.Value, ct), request, ct);
                if (!asked.IsSuccess)
                    return ResultExtensions.ToProblem(asked.Error!);
                if (asked.Value.NewGuestToken is { } token)
                    http.Response.Cookies.Append(GuestCookie, token, Cookie(auth.Value));
                return new AssistantStreamResult(asked.Value, assistant, clock, life.ApplicationStopping);
            })
            .RequireRateLimiting(RateLimitPolicy)
            .WithName("AskAssistant").WithSummary("Ask a question; the answer comes as server-sent events (text, restart, done, error).")
            .Produces<AssistantEvent>(contentType: "text/event-stream").ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status429TooManyRequests);
        group.MapPut("/messages/{number:int}/rating", async (int number, RateAssistantRequest request, HttpContext http, AssistantService assistant,
                IOptions<Application.Accounts.AuthOptions> auth, CancellationToken ct) =>
                (await assistant.RateAsync(await VisitorAsync(http, assistant, auth.Value, ct), number, request, ct)).ToHttpResult())
            .WithName("RateAssistantAnswer").WithSummary("Say whether an answer helped.").ProducesProblem(StatusCodes.Status404NotFound);
        group.MapPost("/end", async (HttpContext http, AssistantService assistant, IOptions<Application.Accounts.AuthOptions> auth, CancellationToken ct) =>
                (await assistant.EndAsync(await VisitorAsync(http, assistant, auth.Value, ct), ct)).ToHttpResult())
            .WithName("EndAssistant").WithSummary("Start over with an empty window.");

        var desk = app.MapGroup("/api/v1/admin/assistant").WithTags("Admin: AI assistant");
        desk.MapGet("/", async (AssistantDeskService service, CancellationToken ct) => TypedResults.Ok(await service.OverviewAsync(ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView))
            .WithName("GetAssistantOverview").WithSummary("Whether the model is ready, the last 30 days in numbers, and the shop's texts for it.");
        desk.MapGet("/questions", async (AssistantFilter? filter, int? page, AssistantDeskService service, CancellationToken ct) =>
                TypedResults.Ok(await service.QuestionsAsync(filter ?? AssistantFilter.All, page ?? 1, ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView))
            .WithName("ListAssistantQuestions").WithSummary("What customers asked, the newest first; also only what it could not answer or what did not help.");
        desk.MapGet("/conversations/{id:guid}", async (Guid id, string? locale, AssistantDeskService service, CancellationToken ct) => (await service.ConversationAsync(id, locale, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView))
            .WithName("GetAssistantConversation").WithSummary("One conversation with the assistant.")
            .Produces<AssistantConversationView>().ProducesProblem(StatusCodes.Status404NotFound);
        desk.MapPut("/texts", async (SaveAssistantTextsRequest request, AssistantDeskService service, CancellationToken ct) => (await service.SaveTextsAsync(request, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.SettingsManage))
            .WithName("SaveAssistantTexts").WithSummary("Save the greeting and the shop's facts for the assistant, per language.")
            .Produces<IReadOnlyList<AssistantTextView>>();
        return app;
    }

    /// <summary>The account, or the guest by the cookie; after signing in the guest's conversation moves into the account.</summary>
    internal static async Task<AssistantVisitor> VisitorAsync(HttpContext http, AssistantService assistant, Application.Accounts.AuthOptions auth, CancellationToken ct)
    {
        var token = http.Request.Cookies[GuestCookie] is { Length: > 0 and <= 64 } value ? value : null;
        if (http.User.Identity?.IsAuthenticated != true)
            return new AssistantVisitor(null, token);
        var userId = http.User.GetUserId();
        if (token is not null)
        {
            await assistant.ClaimAsync(userId, token, ct);
            http.Response.Cookies.Delete(GuestCookie, Cookie(auth));
        }
        return new AssistantVisitor(userId, null);
    }

    private static CookieOptions Cookie(Application.Accounts.AuthOptions auth) => new()
    {
        HttpOnly = true,
        Secure = auth.SecureCookies,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        // A conversation goes on for a day after its last word.
        MaxAge = TimeSpan.FromDays(2),
        IsEssential = true,
    };
}
