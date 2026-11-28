using System.Globalization;
using System.Net;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using OnlineShop.Api.Common;
using OnlineShop.Api.Security;
using OnlineShop.Application.Common;
using OnlineShop.Application.Payments;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Sales;
using OnlineShop.Infrastructure.Payments;

namespace OnlineShop.Api.Endpoints;

/// <summary>
/// Online payment: the offered gateways, starting a payment of the customer's own order (a guest's through its signed
/// link; others' numbers answer 404), and the address gateways send the customer back to, which confirms the payment
/// on the server and forwards to the order page.
/// </summary>
public static class PaymentEndpoints
{
    private const string Prefix = "/api/v1/payments";

    /// <summary>
    /// The gateway's return address: banks post to it from their own site, so the cross-site check lets it through
    /// (it uses no cookie and changes nothing the gateway did not confirm).
    /// </summary>
    public static bool IsGatewayReturn(PathString path) =>
        path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase, out var rest)
        && rest.Value is { } value && value.EndsWith("/return", StringComparison.OrdinalIgnoreCase);

    /// <summary>What the order page is told about the payment (<c>?payment=…</c>).</summary>
    public static string Outcome(PaymentStatus status) => status switch
    {
        PaymentStatus.Succeeded => "paid",
        PaymentStatus.Canceled => "canceled",
        PaymentStatus.Started or PaymentStatus.Verifying => "pending",
        _ => "failed",
    };

    /// <summary>The order page with the outcome, relative to the shop (the API is reached through the storefront).</summary>
    public static string ReturnPath(PaymentReturn result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var separator = result.Path.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return $"/{result.Locale}/{result.Path}{separator}payment={Outcome(result.Status)}";
    }

    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet($"{Prefix}/gateways", (string? currency, PaymentService payments, IOptions<StoreOptions> store) =>
                TypedResults.Ok(payments.Gateways(string.IsNullOrWhiteSpace(currency) ? store.Value.Currency : currency.Trim().ToUpperInvariant())))
            .WithTags("Payments")
            .WithName("ListPaymentGateways").WithSummary("The gateways an amount in the currency (default: the shop's) can be paid with; empty: no online payment.");

        app.MapPost("/api/v1/account/orders/{number:long}/payments", async (long number, StartPaymentRequest request, ClaimsPrincipal user, OrderQueries orders, PaymentService payments, CancellationToken ct) =>
                await StartAsync(await orders.FindIdAsync(number, user.GetUserId(), null, ct), request, payments, ct))
            .WithTags("Account")
            .RequireAuthorization()
            .Validate<StartPaymentRequest>()
            .RequireRateLimiting(CheckoutEndpoints.CheckoutRateLimitPolicy)
            .WithName("PayMyOrder").WithSummary("Start paying one of the customer's orders with a gateway; answers where the browser goes.")
            .Produces<PaymentRedirect>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        app.MapPost("/api/v1/orders/{number:long}/payments", async (long number, string? key, StartPaymentRequest request, OrderQueries orders, PaymentService payments, CancellationToken ct) =>
                await StartAsync(await orders.FindIdAsync(number, null, key, ct), request, payments, ct))
            .WithTags("Orders")
            .Validate<StartPaymentRequest>()
            .RequireRateLimiting(CheckoutEndpoints.CheckoutRateLimitPolicy)
            .WithName("PayOrderByLink").WithSummary("A guest starts paying an order through its signed link; answers where the browser goes.")
            .Produces<PaymentRedirect>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        // Gateways come back with GET (query) or POST (form): both carry their fields.
        app.MapMethods($"{Prefix}/{{id:guid}}/return", [HttpMethods.Get, HttpMethods.Post], async (Guid id, HttpContext http, PaymentService payments, CancellationToken ct) =>
            {
                var fields = http.Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.OrdinalIgnoreCase);
                if (http.Request.HasFormContentType)
                {
                    foreach (var field in await http.Request.ReadFormAsync(ct))
                        fields[field.Key] = field.Value.ToString();
                }
                var result = await payments.CompleteAsync(id, fields, ct);
                return result is null
                    ? ResultExtensions.ToProblem(AppError.NotFound(OrderErrors.NotFound, "Payment not found."))
                    : Results.Redirect(ReturnPath(result));
            })
            .ExcludeFromDescription();

        // Stripe's webhook: completes payments whose customer never came back (signed by Stripe; 404 without a secret).
        app.MapPost($"{Prefix}/stripe/webhook", async (HttpContext http, StripeWebhook webhook, PaymentService payments, CancellationToken ct) =>
            {
                if (!webhook.IsConfigured)
                    return Results.NotFound();
                using var reader = new StreamReader(http.Request.Body, System.Text.Encoding.UTF8);
                var payload = await reader.ReadToEndAsync(ct);
                if (!webhook.IsSigned(payload, http.Request.Headers["Stripe-Signature"]))
                    return Results.BadRequest();
                // Other events, and attempts the shop does not know, are acknowledged and left alone.
                if (StripeWebhook.Read(payload) is { } session)
                    await payments.CompleteAsync(session.PaymentId, session.Callback, ct);
                return Results.Ok();
            })
            .ExcludeFromDescription();

        // PayPal's webhook: checked with PayPal itself (404 without a webhook id), then the attempt is completed.
        app.MapPost($"{Prefix}/paypal/webhook", async (HttpContext http, PayPalGateway paypal, PaymentService payments, CancellationToken ct) =>
            {
                if (!paypal.WebhooksConfigured)
                    return Results.NotFound();
                using var reader = new StreamReader(http.Request.Body, System.Text.Encoding.UTF8);
                var payload = await reader.ReadToEndAsync(ct);
                if (!await paypal.IsSignedAsync(payload, name => http.Request.Headers[name].FirstOrDefault(), ct))
                    return Results.BadRequest();
                if (PayPalGateway.Read(payload) is { } e)
                    await payments.CompleteAsync(e.PaymentId, e.Callback, ct);
                return Results.Ok();
            })
            .ExcludeFromDescription();

        // The fake gateway's bank page (development only: 404 unless the test gateway is on).
        app.MapGet($"{Prefix}/{{id:guid}}/test", async (Guid id, IEnumerable<IPaymentGateway> gateways, PaymentService payments, CancellationToken ct) =>
            {
                var test = gateways.FirstOrDefault(g => g.Key == TestPaymentGateway.GatewayKey);
                var payment = test is { IsEnabled: true } ? await payments.FindStartedAsync(id, test.Key, ct) : null;
                return payment is null
                    ? ResultExtensions.ToProblem(AppError.NotFound(OrderErrors.NotFound, "Payment not found."))
                    : Results.Content(TestPage(id, payment), "text/html; charset=utf-8");
            })
            .ExcludeFromDescription();
        return app;
    }

    private static async Task<IResult> StartAsync(Guid? orderId, StartPaymentRequest request, PaymentService payments, CancellationToken ct) =>
        orderId is { } id
            ? (await payments.StartAsync(id, request, ct)).ToHttpResult()
            : ResultExtensions.ToProblem(AppError.NotFound(OrderErrors.NotFound, "Order not found."));

    /// <summary>A plain page like a bank's: pay (posted back, as Iranian banks do) or cancel (a link, as most others do).</summary>
    internal static string TestPage(Guid id, TestPaymentView payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var back = WebUtility.HtmlEncode($"{Prefix}/{id}/return");
        var amount = WebUtility.HtmlEncode($"{payment.Amount.ToString("0.##", CultureInfo.InvariantCulture)} {payment.Currency}");
        return $"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><meta name="robots" content="noindex">
            <title>Test payment</title></head>
            <body>
            <h1>Test payment</h1>
            <p>Order {payment.OrderNumber.ToString(CultureInfo.InvariantCulture)}: {amount}</p>
            <p>This fake gateway works only on a developer's machine. No money moves.</p>
            <form method="post" action="{back}"><input type="hidden" name="outcome" value="paid"><button type="submit">Pay</button></form>
            <form method="post" action="{back}"><input type="hidden" name="outcome" value="declined"><button type="submit">Decline</button></form>
            <p><a href="{back}?outcome=canceled">Cancel and go back to the shop</a></p>
            </body></html>
            """;
    }
}
