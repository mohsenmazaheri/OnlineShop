using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Sales;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Payments;

/// <param name="Gateway">The key of one of the offered gateways.</param>
/// <param name="Locale">The language of the page the customer pays from (they come back to it).</param>
public sealed record StartPaymentRequest(string Gateway, string? Locale);

public sealed class StartPaymentRequestValidator : AbstractValidator<StartPaymentRequest>
{
    public StartPaymentRequestValidator()
    {
        RuleFor(x => x.Gateway).NotEmpty().WithErrorCode(PaymentErrors.GatewayInvalid).MaximumLength(32).WithErrorCode(PaymentErrors.GatewayInvalid);
    }
}

/// <summary>An attempt as the order page shows it; <see cref="Failure"/> is for staff only.</summary>
/// <param name="RefundableOnline">For staff: what its gateway can still pay back through its API (0: refund by hand).</param>
public sealed record PaymentView(
    Guid Id, DateTime StartedUtc, string Gateway, string GatewayName, decimal Amount, string Currency, PaymentStatus Status, string? TransactionId,
    string? CardMask, string? Failure, decimal RefundableOnline = 0);

/// <summary>Where the customer goes after coming back from the gateway: their order page (a guest's signed link).</summary>
/// <param name="Path">The order's path after the locale ("account/orders/1001" or "order/1001?key=…").</param>
public sealed record PaymentReturn(long OrderNumber, string Locale, string Path, PaymentStatus Status);

/// <summary>The fake gateway's page: what is being paid.</summary>
public sealed record TestPaymentView(long OrderNumber, decimal Amount, string Currency);

/// <summary>
/// Online payment of orders. <see cref="StartAsync"/> records an attempt, keeps the order's items held for the
/// time at the gateway (<see cref="PaymentOptions.SessionMinutes"/>) and sends the customer to the gateway.
/// <see cref="CompleteAsync"/> runs when they come back: it claims the attempt (so a reload or a second callback does
/// nothing twice), asks the gateway on the server whether the money arrived (only while the order still waits for it:
/// a gateway gives back money that was never confirmed) and marks the order paid, which sells the stock and issues
/// the invoice.
/// </summary>
public sealed partial class PaymentService(
    IApplicationDbContext db,
    IEnumerable<IPaymentGateway> gateways,
    StockReservationService reservations,
    OrderLifecycleService lifecycle,
    OrderNotifier notifier,
    IOptions<PaymentOptions> options,
    IOptions<StoreOptions> store,
    IStoreSettings settings,
    TimeProvider clock,
    ILogger<PaymentService> logger)
{
    /// <summary>The gateways a customer can pay an amount in <paramref name="currency"/> with.</summary>
    public IReadOnlyList<PaymentGatewayView> Gateways(string currency) => Offered(gateways, settings, currency);

    /// <summary>
    /// The configured gateways the admin has not turned off that take the currency (also used by the order views).
    /// A gateway turned off still verifies, settles and refunds the payments started with it.
    /// </summary>
    public static IReadOnlyList<PaymentGatewayView> Offered(IEnumerable<IPaymentGateway> gateways, IStoreSettings settings, string currency)
    {
        ArgumentNullException.ThrowIfNull(gateways);
        ArgumentNullException.ThrowIfNull(settings);
        return gateways.Where(g => g.IsEnabled && settings.GatewayOn(g.Key) && g.Supports(currency)).Select(g => new PaymentGatewayView(g.Key, g.Name)).ToList();
    }

    /// <summary>The address the gateway sends the customer back to.</summary>
    public string ReturnUrl(Guid paymentId) => $"{store.Value.PublicUrl.TrimEnd('/')}/api/v1/payments/{paymentId}/return";

    /// <summary>
    /// Starts a payment attempt for a pending order still in time, with a gateway offered for its currency (at most
    /// <see cref="Payment.MaxPerOrder"/> attempts); extends the stock hold and the payment deadline by the session time.
    /// </summary>
    public async Task<Result<PaymentRedirect>> StartAsync(Guid orderId, StartPaymentRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await db.Orders.AsNoTracking().Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.Number, o.Status, o.PaymentDueUtc, o.Total, o.Currency, o.Email, o.PhoneNumber, o.Locale })
            .FirstOrDefaultAsync(cancellationToken);
        if (order is null)
            return AppError.NotFound(OrderErrors.NotFound, "Order not found.");
        var now = clock.GetUtcNow().UtcDateTime;
        if (order.Status != OrderStatus.Pending || order.PaymentDueUtc is not { } due || due <= now)
            return AppError.Conflict(PaymentErrors.NotPayable, "The order does not wait for a payment (any more).");
        var gateway = gateways.FirstOrDefault(g => g.Key == request.Gateway && g.IsEnabled && settings.GatewayOn(g.Key) && g.Supports(order.Currency));
        if (gateway is null)
            return AppError.Validation(PaymentErrors.GatewayInvalid, "Choose one of the offered payment methods.");
        if (await db.Payments.CountAsync(p => p.OrderId == order.Id, cancellationToken) >= Payment.MaxPerOrder)
            return AppError.Conflict(PaymentErrors.TooMany, "Too many payment attempts for this order.");

        // Keep the items held while the customer is at the gateway, so the order is not canceled meanwhile.
        var until = now.AddMinutes(options.Value.SessionMinutes);
        if (await reservations.ExtendAsync(OrderLifecycleService.ReservationReference(order.Number), until, cancellationToken) == 0)
            return AppError.Conflict(PaymentErrors.NotPayable, "The order's items are no longer held.");
        if (until > due)
            await db.Orders.Where(o => o.Id == order.Id && o.Status == OrderStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentDueUtc, until), cancellationToken);

        var locale = request.Locale is { } l && store.Value.LocaleList.Contains(l, StringComparer.Ordinal) ? l : order.Locale;
        var payment = new Payment
        {
            OrderId = order.Id,
            Gateway = gateway.Key,
            Amount = order.Total,
            Currency = order.Currency,
            Locale = locale,
            StartedUtc = now,
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);

        GatewayStartResult started;
        try
        {
            started = await gateway.StartAsync(new GatewayStartRequest(
                payment.Id, order.Number, payment.Amount, payment.Currency, ReturnUrl(payment.Id), locale, order.Email, order.PhoneNumber,
                $"Order {order.Number}"), cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogGatewayError(logger, gateway.Key, order.Number, ex);
            started = GatewayStartResult.Failed("unreachable");
        }

        if (started.Failure is not null || started.Redirect is null)
        {
            payment.Status = PaymentStatus.Failed;
            payment.Failure = Trim(started.Failure ?? "no_redirect", 200);
            payment.CompletedUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(cancellationToken);
            return AppError.Conflict(PaymentErrors.GatewayFailed, "The payment gateway did not answer; try again or choose another one.");
        }
        payment.Reference = Trim(started.Reference, 200);
        await db.SaveChangesAsync(cancellationToken);
        return started.Redirect;
    }

    /// <summary>
    /// The customer came back from the gateway (with the fields it sent). Confirms the payment once and answers where
    /// they go; null for an unknown attempt.
    /// </summary>
    public async Task<PaymentReturn?> CompleteAsync(Guid paymentId, IReadOnlyDictionary<string, string> callback, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
        if (payment is null)
            return null;
        var order = await db.Orders.AsNoTracking().Where(o => o.Id == payment.OrderId)
            .Select(o => new { o.Id, o.Number, o.Status, o.CustomerId }).SingleAsync(cancellationToken);

        var status = payment.Status;
        if (status == PaymentStatus.Started)
        {
            // Claim the attempt: a reload or a second callback finds it taken and only reads the result.
            var claimed = await db.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Started)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Verifying), cancellationToken);
            status = claimed == 1
                ? await VerifyAsync(payment, order.Number, order.Status, callback, cancellationToken)
                : await db.Payments.AsNoTracking().Where(p => p.Id == payment.Id).Select(p => p.Status).SingleAsync(cancellationToken);
        }
        return new PaymentReturn(order.Number, payment.Locale, notifier.PathFor(order.Id, order.Number, order.CustomerId), status);
    }

    /// <summary>The fake gateway's page for one of its started attempts (null otherwise).</summary>
    public Task<TestPaymentView?> FindStartedAsync(Guid paymentId, string gateway, CancellationToken cancellationToken = default) =>
        db.Payments.AsNoTracking()
            .Where(p => p.Id == paymentId && p.Gateway == gateway && p.Status == PaymentStatus.Started)
            .Join(db.Orders, p => p.OrderId, o => o.Id, (p, o) => new TestPaymentView(o.Number, p.Amount, p.Currency))
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Attempts whose customer never came back are closed (the job). Returns how many.</summary>
    public Task<int> ExpireStaleAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var before = now.AddMinutes(-(options.Value.SessionMinutes + 10));
        return db.Payments.Where(p => p.Status == PaymentStatus.Started && p.StartedUtc <= before)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Expired).SetProperty(p => p.CompletedUtc, now), cancellationToken);
    }

    private async Task<PaymentStatus> VerifyAsync(
        Payment payment, long number, OrderStatus orderStatus, IReadOnlyDictionary<string, string> callback, CancellationToken cancellationToken)
    {
        var gateway = gateways.FirstOrDefault(g => g.Key == payment.Gateway && g.IsEnabled);
        if (gateway is null)
            return await FinishAsync(payment.Id, PaymentStatus.Failed, null, null, "gateway_off", cancellationToken);
        // Only while the order still waits: money that is never confirmed goes back to the customer.
        if (orderStatus != OrderStatus.Pending)
            return await FinishAsync(payment.Id, PaymentStatus.Failed, null, null, $"order_{orderStatus.ToString().ToLowerInvariant()}", cancellationToken);

        GatewayVerifyResult result;
        try
        {
            result = await gateway.VerifyAsync(new GatewayVerifyRequest(payment.Id, payment.Reference, payment.Amount, payment.Currency, callback), cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogGatewayError(logger, gateway.Key, number, ex);
            result = new GatewayVerifyResult(GatewayOutcome.Unknown);
        }

        switch (result.Outcome)
        {
            case GatewayOutcome.Unknown:
                // Not decided: the attempt waits again (coming back once more asks again).
                await db.Payments.Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Verifying)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PaymentStatus.Started), cancellationToken);
                return PaymentStatus.Started;
            case GatewayOutcome.Failed:
                return await FinishAsync(payment.Id, PaymentStatus.Failed, null, null, result.Failure ?? "declined", cancellationToken);
            case GatewayOutcome.Canceled:
                return await FinishAsync(payment.Id, PaymentStatus.Canceled, null, null, result.Failure, cancellationToken);
        }

        await FinishAsync(payment.Id, PaymentStatus.Succeeded, result.TransactionId, result.CardMask, null, cancellationToken);
        var paid = await lifecycle.MarkPaidByGatewayAsync(number, $"{gateway.Name} {result.TransactionId}".Trim(), cancellationToken);
        if (!paid.IsSuccess)
        {
            // The money arrived but the order cannot take it (canceled or out of stock meanwhile): staff pay it back.
            LogPaidButRefused(logger, number, paid.Error!.Code);
            await lifecycle.AddSystemNoteAsync(
                number, $"Payment {result.TransactionId} ({payment.Amount} {payment.Currency}, {gateway.Name}) arrived, but the order could not be marked paid ({paid.Error.Code}): refund it.",
                cancellationToken);
        }
        return PaymentStatus.Succeeded;
    }

    private async Task<PaymentStatus> FinishAsync(
        Guid paymentId, PaymentStatus status, string? transactionId, string? cardMask, string? failure, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var transaction = Trim(transactionId, 200);
        var card = Trim(cardMask, 32);
        var reason = Trim(failure, 200);
        await db.Payments.Where(p => p.Id == paymentId).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Status, status)
            .SetProperty(p => p.TransactionId, transaction)
            .SetProperty(p => p.CardMask, card)
            .SetProperty(p => p.Failure, reason)
            .SetProperty(p => p.CompletedUtc, now), cancellationToken);
        return status;
    }

    private static string? Trim(string? text, int length) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim() is var t && t.Length > length ? t[..length] : text.Trim();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The payment gateway {Gateway} failed for order {Number}.")]
    private static partial void LogGatewayError(ILogger logger, string gateway, long number, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "A payment for order {Number} arrived, but the order could not be marked paid ({Code}); it must be refunded.")]
    private static partial void LogPaidButRefused(ILogger logger, long number, string code);
}
