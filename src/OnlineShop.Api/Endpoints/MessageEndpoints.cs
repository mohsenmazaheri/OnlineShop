using System.Security.Claims;
using System.Text;
using OnlineShop.Api.Common;
using OnlineShop.Api.Security;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Common;
using OnlineShop.Application.Messaging;
using OnlineShop.Domain.Customers;

namespace OnlineShop.Api.Endpoints;

/// <summary>
/// Customer communication (10h): newsletter sign-up with double opt-in, wishlist alerts, the contact form, the staff
/// inbox and the subscriber list. Unsubscribe links work without signing in (signed tokens) and accept the one-click
/// POST of mail clients (RFC 8058: token in the query, a form body that is ignored).
/// </summary>
public static class MessageEndpoints
{
    public const string MessageRateLimitPolicy = "messages";

    private static IResult Accepted(Result<bool> result) => result.IsSuccess ? TypedResults.Accepted((string?)null) : result.ToHttpResult();

    private static IResult Done(Result<bool> result) => result.IsSuccess ? TypedResults.NoContent() : result.ToHttpResult();

    /// <summary>The token of an unsubscribe call: in the query (one-click) or as JSON <c>{ "token": … }</c> (the web page).</summary>
    private static async Task<string?> TokenAsync(string? token, HttpRequest request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(token) || !request.HasJsonContentType())
            return token;
        try
        {
            return (await request.ReadFromJsonAsync<NewsletterTokenRequest>(ct))?.Token;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public static IEndpointRouteBuilder MapMessageEndpoints(this IEndpointRouteBuilder app)
    {
        var open = app.MapGroup("/api/v1").WithTags("Messages").RequireRateLimiting(MessageRateLimitPolicy);
        open.MapPost("/newsletter", async (NewsletterRequest request, NewsletterService newsletter, CancellationToken ct) =>
                Accepted(await newsletter.SubscribeAsync(request, ct)))
            .WithName("SubscribeNewsletter")
            .WithSummary("Ask to join the newsletter: sends a confirmation link. The same answer whether the address is new or known.")
            .Produces(StatusCodes.Status202Accepted).ProducesProblem(StatusCodes.Status400BadRequest);
        open.MapPost("/newsletter/confirm", async (NewsletterTokenRequest request, NewsletterService newsletter, CancellationToken ct) =>
                Done(await newsletter.ConfirmAsync(request.Token, ct)))
            .WithName("ConfirmNewsletter").WithSummary("Use the link from the confirmation email.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest);
        open.MapPost("/newsletter/unsubscribe", async (string? token, HttpRequest http, NewsletterService newsletter, CancellationToken ct) =>
                Done(await newsletter.UnsubscribeAsync(await TokenAsync(token, http, ct), ct)))
            .WithName("UnsubscribeNewsletter").WithSummary("Leave the newsletter with the link of a newsletter (also the one-click POST of mail clients).")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest);
        open.MapPost("/alerts/unsubscribe", async (string? token, HttpRequest http, WishlistAlertService alerts, CancellationToken ct) =>
                Done(await alerts.UnsubscribeAsync(await TokenAsync(token, http, ct), ct)))
            .WithName("UnsubscribeAlerts").WithSummary("Stop wishlist alerts with the link of an alert email (also one-click).")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status400BadRequest);
        open.MapPost("/contact", async (ContactRequest request, ICurrentUser user, ContactService contact, CancellationToken ct) =>
                Accepted(await contact.SubmitAsync(request, user.UserId, ct)))
            .WithName("SendContactMessage").WithSummary("Send a message to the shop from the contact form.")
            .Produces(StatusCodes.Status202Accepted).ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status429TooManyRequests);

        var account = app.MapGroup("/api/v1/account").WithTags("Account").RequireAuthorization();
        account.MapGet("/newsletter", async (ClaimsPrincipal user, NewsletterService newsletter, CancellationToken ct) =>
                TypedResults.Ok(await newsletter.AccountAsync(user.GetUserId(), ct)))
            .WithName("GetMyNewsletter").WithSummary("Whether the account's email is on the newsletter list.");
        account.MapPut("/newsletter", async (AccountNewsletterRequest request, ClaimsPrincipal user, NewsletterService newsletter, CancellationToken ct) =>
                (await newsletter.SetAccountAsync(user.GetUserId(), request, ct)).ToHttpResult())
            .WithName("SetMyNewsletter").WithSummary("Join (with a confirmed email, no link needed) or leave the newsletter.")
            .Produces<AccountNewsletterView>();
        account.MapGet("/alerts", async (ClaimsPrincipal user, WishlistAlertService alerts, CancellationToken ct) =>
                TypedResults.Ok(await alerts.GetAsync(user.GetUserId(), ct)))
            .WithName("GetMyAlerts").WithSummary("Whether wishlist alerts (back in stock, cheaper) are on.");
        account.MapPut("/alerts", async (WishlistAlertRequest request, ClaimsPrincipal user, WishlistAlertService alerts, CancellationToken ct) =>
                (await alerts.SetAsync(user.GetUserId(), request, ct)).ToHttpResult())
            .WithName("SetMyAlerts").WithSummary("Turn wishlist alerts on (needs a confirmed email) or off.")
            .Produces<WishlistAlertView>();

        var inbox = app.MapGroup("/api/v1/admin/messages").WithTags("Admin: messages");
        inbox.MapGet("/", async (ContactStatus? status, string? q, int? page, ContactService contact, CancellationToken ct) =>
                TypedResults.Ok(await contact.ListAsync(status, q, page ?? 1, ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView))
            .WithName("ListContactMessages").WithSummary("Contact form messages, the newest first.");
        inbox.MapGet("/{id:guid}", async (Guid id, ContactService contact, CancellationToken ct) => (await contact.GetAsync(id, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView))
            .WithName("GetContactMessage").WithSummary("One message with the answers sent.")
            .Produces<ContactDetail>();
        inbox.MapPost("/{id:guid}/reply", async (Guid id, ContactReplyRequest request, ContactService contact, CancellationToken ct) =>
                (await contact.ReplyAsync(id, request, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersManage))
            .WithName("ReplyContactMessage").WithSummary("Email an answer to the sender (kept only when it was sent).")
            .Produces<ContactDetail>();
        inbox.MapPut("/{id:guid}/status", async (Guid id, ContactStatusRequest request, ContactService contact, CancellationToken ct) =>
                (await contact.SetStatusAsync(id, request, ct)).ToHttpResult())
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersManage))
            .WithName("SetContactMessageStatus").WithSummary("Mark a message new, answered or closed.")
            .Produces<ContactDetail>();

        var list = app.MapGroup("/api/v1/admin/newsletter").WithTags("Admin: messages");
        list.MapGet("/", async (NewsletterStatus? status, string? q, int? page, NewsletterService newsletter, CancellationToken ct) =>
                TypedResults.Ok(await newsletter.ListAsync(status, q, page ?? 1, ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView))
            .WithName("ListNewsletterSubscribers").WithSummary("Newsletter addresses with their status and counts.");
        list.MapGet("/export.csv", async (NewsletterService newsletter, CancellationToken ct) =>
            {
                // A byte order mark so spreadsheet programs read Persian and Armenian addresses' languages right.
                var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(await newsletter.ExportCsvAsync(ct))).ToArray();
                return TypedResults.File(bytes, "text/csv; charset=utf-8", "newsletter-subscribers.csv");
            })
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersView))
            .WithName("ExportNewsletterSubscribers").WithSummary("The confirmed addresses as CSV, each with its unsubscribe links, for a mailing tool.")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");
        list.MapDelete("/{id:guid}", async (Guid id, NewsletterService newsletter, CancellationToken ct) =>
                Done(await newsletter.DeleteAsync(id, ct)))
            .RequireAuthorization(Permissions.Policy(Permissions.CustomersManage))
            .WithName("DeleteNewsletterSubscriber").WithSummary("Remove an address for good.")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }
}
