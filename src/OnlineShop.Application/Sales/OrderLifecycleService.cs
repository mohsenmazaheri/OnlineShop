using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Application.Inventory;
using OnlineShop.Application.Notifications;
using Microsoft.Extensions.Options;
using OnlineShop.Domain.Sales;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Sales;

/// <summary>
/// Moves orders through their life (see <see cref="OrderTransitions"/>). Every change claims the order with a
/// conditional UPDATE ("status = expected"), so two staff members or the expiry job can never both act; it is
/// written to the history and the customer is told.
/// <list type="bullet">
/// <item>Paid (by a gateway's confirmed payment, or by staff for money received otherwise): the held stock is sold and
/// the invoice is issued (the next number, in the same transaction). When the hold ran out meanwhile, the stock is
/// held again first, or the change is refused when it is gone.</item>
/// <item>Canceled before payment (by staff or when the payment time runs out): the held stock and the discount code's
/// use are given back. Canceled after payment (not yet shipped): the sold stock comes back as "Return" movements and
/// the refund is recorded apart (<see cref="ReturnService.RefundAsync"/>).</item>
/// </list>
/// </summary>
public sealed class OrderLifecycleService(
    IApplicationDbContext db,
    StockReservationService reservations,
    DiscountCodeService discounts,
    StockLedger ledger,
    SalesSettingsService settings,
    OrderNotifier notifier,
    ShopAlerts alerts,
    ICurrentUser currentUser,
    IStoreSettings storeSettings,
    TimeProvider clock)
{
    /// <summary>The reference of the order's stock reservations.</summary>
    public static string ReservationReference(long number) => $"order:{number}";

    /// <summary>Staff record a payment made outside the shop (card to card, cash).</summary>
    public Task<Result<OrderStatus>> MarkPaidAsync(long number, OrderActionRequest request, CancellationToken cancellationToken = default) =>
        PayAsync(number, request?.Text, bySystem: false, cancellationToken);

    /// <summary>
    /// A payment gateway confirmed the money (no staff member acts): the order is paid and the shop is told it can be
    /// sent; <paramref name="reference"/> is for staff.
    /// </summary>
    public async Task<Result<OrderStatus>> MarkPaidByGatewayAsync(long number, string reference, CancellationToken cancellationToken = default)
    {
        var paid = await PayAsync(number, reference, bySystem: true, cancellationToken);
        if (paid.IsSuccess)
            await alerts.SendAsync(number, ShopAlert.Paid, null, cancellationToken);
        return paid;
    }

    private Task<Result<OrderStatus>> PayAsync(long number, string? text, bool bySystem, CancellationToken cancellationToken) =>
        ChangeAsync(number, OrderStatus.Pending, OrderStatus.Paid, text, OrderNotice.Paid, cancellationToken, async (order, ct) =>
        {
            var error = await SellAsync(order, ct);
            if (error is null)
                await IssueInvoiceAsync(order, ct);
            return error;
        }, bySystem);

    /// <summary>A note of the shop itself for staff (a payment that needs attention).</summary>
    public async Task AddSystemNoteAsync(long number, string text, CancellationToken cancellationToken = default)
    {
        var id = await db.Orders.Where(o => o.Number == number).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(cancellationToken);
        if (id is null)
            return;
        db.OrderEvents.Add(new OrderEvent { OrderId = id.Value, Kind = OrderEventKind.Note, Text = text.Length > 1000 ? text[..1000] : text, IsInternal = true });
        await db.SaveChangesAsync(cancellationToken);
        await alerts.SendAsync(number, ShopAlert.NeedsAttention, text, cancellationToken);
    }

    public Task<Result<OrderStatus>> CompleteAsync(long number, OrderActionRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(number, null, OrderStatus.Completed, request?.Text, null, cancellationToken, async (order, ct) =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            await db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.CompletedUtc, now), ct);
            return null;
        });

    /// <summary>Before payment the held stock is released; after payment (not shipped) the sold stock comes back.</summary>
    public Task<Result<OrderStatus>> CancelAsync(long number, OrderActionRequest request, CancellationToken cancellationToken = default) =>
        ChangeAsync(number, null, OrderStatus.Canceled, request?.Text, OrderNotice.Canceled, cancellationToken,
            (order, ct) => order.Status == OrderStatus.Paid ? RestockAsync(order, ct) : GiveBackAsync(order, ct));

    /// <summary>Paid → Shipped with the carrier and tracking code; the customer is told (email, SMS, push).</summary>
    public async Task<Result<OrderStatus>> ShipAsync(long number, ShipOrderRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var carrier = request.Carrier.Trim();
        var code = request.TrackingCode.Trim();
        return await ChangeAsync(number, OrderStatus.Paid, OrderStatus.Shipped, null, OrderNotice.Shipped, cancellationToken, async (order, ct) =>
        {
            await db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.TrackingCarrier, carrier).SetProperty(o => o.TrackingCode, code), ct);
            db.OrderEvents.Add(new OrderEvent { OrderId = order.Id, Kind = OrderEventKind.TrackingSet, Text = $"{carrier} {code}", ActorUserId = currentUser.UserId });
            return null;
        });
    }

    /// <summary>A note for staff only.</summary>
    public async Task<Result<bool>> AddNoteAsync(long number, OrderNoteRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var id = await db.Orders.Where(o => o.Number == number).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(cancellationToken);
        if (id is null)
            return AppError.NotFound(OrderErrors.NotFound, "Order not found.");
        db.OrderEvents.Add(new OrderEvent { OrderId = id.Value, Kind = OrderEventKind.Note, Text = request.Text.Trim(), IsInternal = true, ActorUserId = currentUser.UserId });
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Cancels the unpaid orders whose payment time ran out (the expiry job). Returns how many.</summary>
    public async Task<int> CancelExpiredAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.Pending && o.PaymentDueUtc != null && o.PaymentDueUtc <= now)
            .OrderBy(o => o.PaymentDueUtc).Select(o => o.Number).Take(100)
            .ToListAsync(cancellationToken);
        var canceled = 0;
        foreach (var number in due)
        {
            var result = await ChangeAsync(number, OrderStatus.Pending, OrderStatus.Canceled, null, OrderNotice.PaymentExpired, cancellationToken, async (order, ct) =>
            {
                // After giving back: the reservation calls clear the change tracker.
                var error = await GiveBackAsync(order, ct);
                db.OrderEvents.Add(new OrderEvent { OrderId = order.Id, Kind = OrderEventKind.PaymentExpired });
                return error;
            }, bySystem: true);
            if (result.IsSuccess)
                canceled++;
        }
        return canceled;
    }

    private sealed record Target(Guid Id, long Number, OrderStatus Status, bool IsPickup, Guid? DiscountCodeId);

    /// <param name="from">The status the order must be in (null: any status the transition table allows).</param>
    private async Task<Result<OrderStatus>> ChangeAsync(
        long number, OrderStatus? from, OrderStatus to, string? text, OrderNotice? notice, CancellationToken cancellationToken,
        Func<Target, CancellationToken, Task<AppError?>>? work = null, bool bySystem = false)
    {
        var order = await db.Orders.AsNoTracking().Where(o => o.Number == number)
            .Select(o => new Target(o.Id, o.Number, o.Status, o.IsPickup, o.DiscountCodeId))
            .FirstOrDefaultAsync(cancellationToken);
        if (order is null)
            return AppError.NotFound(OrderErrors.NotFound, "Order not found.");
        if ((from is not null && order.Status != from) || !Allowed(order, to))
            return AppError.Conflict(OrderErrors.StatusInvalid, $"An order that is {order.Status} cannot become {to}.");

        var actor = bySystem ? null : currentUser.UserId;
        var result = await db.InTransactionAsync<OrderStatus>(async () =>
        {
            var claimed = await db.Orders.Where(o => o.Id == order.Id && o.Status == order.Status)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, to), cancellationToken);
            if (claimed == 0)
                return AppError.Conflict(OrderErrors.StatusInvalid, "The order changed meanwhile.");
            if (work is not null && await work(order, cancellationToken) is { } error)
                return error;
            db.OrderEvents.Add(new OrderEvent { OrderId = order.Id, Kind = OrderEventKind.StatusChanged, Status = to, ActorUserId = actor });
            // A cancellation's reason is for the customer; any other note (a payment reference) is for staff only.
            if (!string.IsNullOrWhiteSpace(text))
                db.OrderEvents.Add(new OrderEvent { OrderId = order.Id, Kind = OrderEventKind.Note, Text = text.Trim(), ActorUserId = actor, IsInternal = to != OrderStatus.Canceled });
            await db.SaveChangesAsync(cancellationToken);
            return to;
        }, cancellationToken);
        db.ChangeTracker.Clear();

        // A cancellation's reason goes to the customer; other texts are internal.
        if (result.IsSuccess && notice is { } n)
            await notifier.NotifyAsync(order.Id, n, null, to == OrderStatus.Canceled ? text : null, cancellationToken);
        return result;
    }

    private static bool Allowed(Target order, OrderStatus to)
    {
        var actions = OrderTransitions.For(order.Status, order.IsPickup);
        return to switch
        {
            OrderStatus.Paid => actions.CanMarkPaid,
            OrderStatus.Shipped => actions.CanShip,
            OrderStatus.Completed => actions.CanComplete,
            OrderStatus.Canceled => actions.CanCancel,
            _ => false,
        };
    }

    /// <summary>The held stock is sold; a hold that ran out is renewed first (or the payment is refused: nothing left).</summary>
    private async Task<AppError?> SellAsync(Target order, CancellationToken cancellationToken)
    {
        var reference = ReservationReference(order.Number);
        var committed = await reservations.CommitAsync(reference, reference, cancellationToken);
        if (committed.IsSuccess)
            return null;
        if (committed.Error!.Code != ReservationErrors.NothingReserved)
            return committed.Error;

        // The hold ran out (maybe not yet released by the job): release what is left, hold again, then sell.
        await reservations.ReleaseAsync(reference, cancellationToken);
        var items = await db.OrderItems.AsNoTracking().Where(i => i.OrderId == order.Id)
            .Select(i => new { i.ProductId, i.VariantId, i.Quantity }).ToListAsync(cancellationToken);
        var held = await reservations.ReserveAsync(
            reference, items.Select(i => new ReservationInput(new StockItem(i.ProductId, i.VariantId), i.Quantity)).ToList(), cancellationToken: cancellationToken);
        if (!held.IsSuccess)
            return AppError.Conflict(OrderErrors.NotAvailable, "Some items of the order are no longer in stock.");
        committed = await reservations.CommitAsync(reference, reference, cancellationToken);
        return committed.IsSuccess ? null : committed.Error;
    }

    /// <summary>
    /// The invoice: the next number of the one sequence (the unique index refuses a duplicate, the transaction then
    /// rolls back, so numbers never repeat or skip) with the seller's details as they are now.
    /// </summary>
    private async Task IssueInvoiceAsync(Target order, CancellationToken cancellationToken)
    {
        var seller = await settings.GetAsync(cancellationToken);
        var number = (await db.Invoices.MaxAsync(i => (long?)i.Number, cancellationToken) ?? 0) + 1;
        db.Invoices.Add(new Invoice
        {
            Number = number,
            OrderId = order.Id,
            IssuedUtc = clock.GetUtcNow().UtcDateTime,
            SellerName = seller.SellerName ?? storeSettings.Name,
            SellerAddress = seller.SellerAddress,
            SellerTaxNumber = seller.SellerTaxNumber,
            Note = seller.InvoiceNote,
        });
        db.OrderEvents.Add(new OrderEvent { OrderId = order.Id, Kind = OrderEventKind.Invoiced, Text = number.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }

    /// <summary>A paid order canceled before shipping: its sold units come back into the default warehouse.</summary>
    private async Task<AppError?> RestockAsync(Target order, CancellationToken cancellationToken)
    {
        var warehouse = await ledger.DefaultWarehouseIdAsync(cancellationToken);
        var items = await db.OrderItems.AsNoTracking().Where(i => i.OrderId == order.Id)
            .Select(i => new { i.ProductId, i.VariantId, i.Quantity }).ToListAsync(cancellationToken);
        foreach (var item in items)
        {
            var posted = await ledger.PostAsync(warehouse, new StockItem(item.ProductId, item.VariantId), Domain.Inventory.StockMovementKind.Return, item.Quantity,
                ReservationReference(order.Number), "canceled", cancellationToken: cancellationToken);
            if (!posted.IsSuccess)
                return posted.Error;
        }
        if (order.DiscountCodeId is { } codeId)
            await discounts.UnclaimAsync(codeId, cancellationToken);
        return null;
    }

    /// <summary>The held stock goes back on sale and the discount code may be used again.</summary>
    private async Task<AppError?> GiveBackAsync(Target order, CancellationToken cancellationToken)
    {
        await reservations.ReleaseAsync(ReservationReference(order.Number), cancellationToken);
        if (order.DiscountCodeId is { } codeId)
            await discounts.UnclaimAsync(codeId, cancellationToken);
        return null;
    }
}
