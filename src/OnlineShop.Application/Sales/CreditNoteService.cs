using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OnlineShop.Application.Common;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Sales;

namespace OnlineShop.Application.Sales;

/// <summary>
/// Issues the credit notes (corrective invoices) of refunds: every refund of an invoiced order, recorded after its
/// invoice, gets one, with the next number of the credit notes' own sequence. Called right after a refund is recorded
/// and every minute by the sales maintenance job, so a refund whose credit note could not be issued at once (two
/// refunds took the same number) still gets one. Refunds of money that never became an invoice get none.
/// </summary>
public sealed partial class CreditNoteService(
    IApplicationDbContext db,
    SalesSettingsService settings,
    IStoreSettings storeSettings,
    TimeProvider clock,
    ILogger<CreditNoteService> logger)
{
    private const int Attempts = 3;
    private const int BatchSize = 100;

    /// <summary>The tax inside a refund: the invoice's share of tax in its total, rounded like the order's amounts.</summary>
    public static decimal TaxShare(decimal amount, decimal orderTax, decimal orderTotal, int decimals) =>
        orderTotal <= 0 || orderTax <= 0 ? 0 : Math.Min(amount, CheckoutPricing.Round(amount * orderTax / orderTotal, decimals));

    /// <summary>Issues the missing credit notes, oldest refund first; answers how many.</summary>
    public async Task<int> IssueMissingAsync(CancellationToken cancellationToken = default)
    {
        var issued = 0;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                int batch;
                do
                {
                    batch = await IssueBatchAsync(cancellationToken);
                    issued += batch;
                }
                while (batch == BatchSize);
                return issued;
            }
            catch (DbUpdateException ex) when (attempt < Attempts)
            {
                // Another request took the same number (unique index): start again from the numbers as they are now.
                db.ChangeTracker.Clear();
                LogRetry(logger, ex);
            }
        }
    }

    private sealed record Pending(Guid RefundId, Guid OrderId, Guid InvoiceId, decimal Amount);

    private async Task<int> IssueBatchAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Refunds.AsNoTracking()
            .Where(r => !db.CreditNotes.Any(c => c.RefundId == r.Id))
            .Join(db.Invoices, r => r.OrderId, i => i.OrderId, (r, i) => new { Refund = r, Invoice = i })
            .Where(x => x.Refund.CreatedUtc >= x.Invoice.IssuedUtc)
            .OrderBy(x => x.Refund.CreatedUtc).ThenBy(x => x.Refund.Id)
            .Select(x => new Pending(x.Refund.Id, x.Refund.OrderId, x.Invoice.Id, x.Refund.Amount))
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        if (pending.Count == 0)
            return 0;

        var orderIds = pending.Select(p => p.OrderId).Distinct().ToList();
        var orders = await db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.Tax, o.Total, o.Currency }).ToDictionaryAsync(o => o.Id, cancellationToken);
        var codes = orders.Values.Select(o => o.Currency).Distinct().ToList();
        var decimals = await db.Currencies.AsNoTracking().Where(c => codes.Contains(c.Code))
            .ToDictionaryAsync(c => c.Code, c => c.Decimals, StringComparer.Ordinal, cancellationToken);
        var seller = await settings.GetAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var next = (await db.CreditNotes.MaxAsync(c => (long?)c.Number, cancellationToken) ?? 0) + 1;

        foreach (var refund in pending)
        {
            var order = orders[refund.OrderId];
            var places = decimals.TryGetValue(order.Currency, out var set) ? set : CheckoutPricing.DefaultDecimals(order.Currency);
            db.CreditNotes.Add(new CreditNote
            {
                Number = next++,
                OrderId = refund.OrderId,
                InvoiceId = refund.InvoiceId,
                RefundId = refund.RefundId,
                IssuedUtc = now,
                Amount = refund.Amount,
                Tax = TaxShare(refund.Amount, order.Tax, order.Total, places),
                SellerName = seller.SellerName ?? storeSettings.Name,
                SellerAddress = seller.SellerAddress,
                SellerTaxNumber = seller.SellerTaxNumber,
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        return pending.Count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "A credit note number was taken at the same time; issuing again.")]
    private static partial void LogRetry(ILogger logger, Exception exception);
}
