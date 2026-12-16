using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Messaging;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Sales;

namespace OnlineShop.Application.Sales;

public sealed record OrderMessageRequest(string Text);

/// <summary>
/// Messages about one order between the customer and the shop, kept in the order's history as public
/// <see cref="OrderEventKind.CustomerMessage"/>/<see cref="OrderEventKind.StaffMessage"/> entries. The shop hears of a
/// customer's message at its contact email; the customer of staff's answer by email and push (<see cref="OrderNotifier"/>).
/// </summary>
public sealed partial class OrderMessageService(
    IApplicationDbContext db,
    OrderNotifier notifier,
    IEmailSender email,
    ICurrentUser currentUser,
    IStoreSettings settings,
    IOptions<StoreOptions> store,
    TimeProvider clock,
    ILogger<OrderMessageService> logger)
{
    public const int MaxLength = 1000;

    /// <summary>Customer messages per order in a day (a shop is not a chat).</summary>
    public const int MaxPerDay = 10;

    /// <param name="orderId">The order, already checked to be the customer's own or opened with its signed link.</param>
    public async Task<Result<bool>> PostByCustomerAsync(Guid orderId, OrderMessageRequest request, CancellationToken cancellationToken = default)
    {
        if (Text(request) is not { } text)
            return AppError.Validation(OrderErrors.MessageRequired, "Write a message of at most 1000 characters.");
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-1);
        if (await db.OrderEvents.CountAsync(e => e.OrderId == orderId && e.Kind == OrderEventKind.CustomerMessage && e.CreatedUtc > since, cancellationToken) >= MaxPerDay)
            return AppError.TooManyRequests(OrderErrors.MessageLimit, "Too many messages on this order today.");

        var order = await db.Orders.AsNoTracking().Where(o => o.Id == orderId).Select(o => new { o.Number, o.Email }).FirstAsync(cancellationToken);
        db.OrderEvents.Add(new OrderEvent { OrderId = orderId, Kind = OrderEventKind.CustomerMessage, Text = text });
        await db.SaveChangesAsync(cancellationToken);

        if (settings.Values.ContactEmail is { Length: > 0 } shop)
        {
            var locale = store.Value.DefaultLocale;
            var link = new Uri($"{store.Value.PublicUrl.TrimEnd('/')}/{locale}/admin/orders/{order.Number}");
            try
            {
                await email.SendAsync(CustomerEmails.OrderMessageToShop(locale, shop, settings.Name, order.Number, text, link, order.Email), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogForwardFailed(logger, order.Number, ex);
            }
        }
        return true;
    }

    /// <summary>Staff's answer on the order: shown to the customer and sent to them.</summary>
    public async Task<Result<bool>> PostByStaffAsync(long number, OrderMessageRequest request, CancellationToken cancellationToken = default)
    {
        if (Text(request) is not { } text)
            return AppError.Validation(OrderErrors.MessageRequired, "Write a message of at most 1000 characters.");
        var orderId = await db.Orders.AsNoTracking().Where(o => o.Number == number).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(cancellationToken);
        if (orderId is not { } id)
            return AppError.NotFound(OrderErrors.NotFound, $"No order {number}.");
        db.OrderEvents.Add(new OrderEvent { OrderId = id, Kind = OrderEventKind.StaffMessage, Text = text, ActorUserId = currentUser.UserId });
        await db.SaveChangesAsync(cancellationToken);
        await notifier.NotifyAsync(id, OrderNotice.Message, null, text, cancellationToken);
        return true;
    }

    private static string? Text(OrderMessageRequest? request)
    {
        var text = request?.Text?.Trim();
        return string.IsNullOrEmpty(text) || text.Length > MaxLength ? null : text;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The customer's message on order {Number} could not be forwarded to the shop.")]
    private static partial void LogForwardFailed(ILogger logger, long number, Exception exception);
}
