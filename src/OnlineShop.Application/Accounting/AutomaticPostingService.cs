using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Application.Sales;
using OnlineShop.Domain.Accounting;
using OnlineShop.Domain.Inventory;
using OnlineShop.Domain.Sales;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Accounting;

/// <summary>What an automatic entry books, as stored with it (<see cref="JournalEntry.SourceType"/>).</summary>
public static class EntrySources
{
    public const string Sale = "sale";
    public const string Refund = "refund";
    public const string Deposit = "deposit";
    public const string Stock = "stock";
    public const string Opening = "opening";
}

/// <summary>A paid order as its sale entry needs it (amounts in the order's currency).</summary>
public sealed record SaleSource(
    long InvoiceNumber, DateTime IssuedUtc, Guid OrderId, long OrderNumber, string Currency, decimal ExchangeRate, decimal Subtotal, decimal Discount,
    decimal Shipping, decimal Tax, decimal TaxRate, bool PricesIncludeTax, decimal Total);

/// <summary>
/// Books the shop's own entries for what happened from <see cref="AccountingSettings.AutomaticFrom"/> on, each at most
/// once (the job runs every minute; an entry names its source, so what is still unbooked is found by a query):
/// <list type="bullet">
/// <item>A paid order (its invoice): the money received (gateways, or bank when staff confirmed it by hand), sales,
/// shipping and tax (taken out of the prices when they include it), the discount, and the cost of the goods sold
/// (from the sale lines of the stock ledger).</item>
/// <item>A refund: sales returns (or the customer's deposit, for money that came for an order that could not take it)
/// against the gateway or the bank.</item>
/// <item>Money that came for an order that could not take it: a customer deposit.</item>
/// <item>Stock movements other than sales and transfers: purchases (payable), issues and corrections (inventory
/// differences), returns (back out of the cost of goods sold), at their unit cost.</item>
/// <item>Once: the stock held before that day, as the opening inventory.</item>
/// </list>
/// Amounts in another currency are booked in the base currency at the order's rate (the line keeps the original).
/// </summary>
public sealed partial class AutomaticPostingService(
    IApplicationDbContext db, LedgerService ledger, IOptions<StoreOptions> store, TimeProvider clock, StoreTime time, ILogger<AutomaticPostingService> logger)
{
    public const int BatchSize = 200;

    /// <summary>Money that came for an order but found no invoice this long after is a deposit (not a sale caught midway).</summary>
    public static readonly TimeSpan DepositDelay = TimeSpan.FromMinutes(5);

    /// <summary>Books what is not booked yet; returns how many entries.</summary>
    public async Task<int> PostPendingAsync(CancellationToken cancellationToken = default)
    {
        if (!await db.LedgerAccounts.AnyAsync(cancellationToken))
            return 0;
        var settings = await SettingsAsync(cancellationToken);
        var from = settings.AutomaticFrom!.Value;
        var booked = 0;
        if (!settings.OpeningBooked)
            booked += await OpeningAsync(from, cancellationToken);
        booked += await SalesAsync(from, cancellationToken);
        booked += await DepositsAsync(from, cancellationToken);
        booked += await RefundsAsync(from, cancellationToken);
        booked += await StockAsync(from, cancellationToken);
        return booked;
    }

    /// <summary>The settings row, with the day automatic entries start (when the chart was made, if not set).</summary>
    private async Task<AccountingSettings> SettingsAsync(CancellationToken cancellationToken)
    {
        var settings = await db.AccountingSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = new AccountingSettings();
            db.AccountingSettings.Add(settings);
        }
        if (settings.AutomaticFrom is null)
        {
            settings.AutomaticFrom = await db.LedgerAccounts.IgnoreQueryFilters().MinAsync(a => (DateTime?)a.CreatedUtc, cancellationToken)
                ?? clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(cancellationToken);
        }
        return settings;
    }

    private async Task<int> OpeningAsync(DateTime from, CancellationToken cancellationToken)
    {
        var lines = await db.StockMovements.AsNoTracking().Where(m => m.CreatedUtc < from && m.UnitCost != null)
            .Select(m => new { m.Quantity, m.UnitCost }).ToListAsync(cancellationToken);
        var value = Math.Round(lines.Sum(l => l.Quantity * l.UnitCost!.Value), Ledger.Decimals, MidpointRounding.AwayFromZero);
        var booked = 0;
        if (value > 0)
        {
            var entry = new AutomaticEntry("opening:inventory", Ledger.ToDate(from), Text(Texts.Opening),
                [new(AccountRoles.Inventory, value, 0), new(AccountRoles.OpeningBalance, 0, value)], EntrySources.Opening, Guid.Empty);
            if (!await BookAsync(entry, cancellationToken))
                return 0;
            booked = 1;
        }
        await db.AccountingSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.OpeningBooked, true), cancellationToken);
        return booked;
    }

    private async Task<int> SalesAsync(DateTime from, CancellationToken cancellationToken)
    {
        var sources = await db.Invoices.AsNoTracking()
            .Where(i => i.IssuedUtc >= from && !db.JournalEntries.Any(e => e.SourceType == EntrySources.Sale && e.SourceId == i.OrderId))
            .OrderBy(i => i.Number).Take(BatchSize)
            .Join(db.Orders.IgnoreQueryFilters(), i => i.OrderId, o => o.Id, (i, o) => new SaleSource(
                i.Number, i.IssuedUtc, o.Id, o.Number, o.Currency, o.ExchangeRate, o.Subtotal, o.Discount, o.Shipping, o.Tax, o.TaxRate, o.PricesIncludeTax, o.Total))
            .ToListAsync(cancellationToken);
        var booked = 0;
        foreach (var sale in sources)
        {
            var reference = OrderLifecycleService.ReservationReference(sale.OrderNumber);
            var sold = await db.StockMovements.AsNoTracking().Where(m => m.Reference == reference && m.Kind == StockMovementKind.Sale)
                .Select(m => new { m.Quantity, m.UnitCost }).ToListAsync(cancellationToken);
            var cost = Math.Round(sold.Sum(m => -m.Quantity * (m.UnitCost ?? 0)), Ledger.Decimals, MidpointRounding.AwayFromZero);
            var online = await db.Payments.AnyAsync(p => p.OrderId == sale.OrderId && p.Status == PaymentStatus.Succeeded, cancellationToken);
            var lines = SaleLines(sale, Math.Max(0, cost), online, store.Value.Currency);
            if (!lines.Any(l => l.Debit > 0))
                continue;
            var entry = new AutomaticEntry($"order:{sale.OrderNumber}:paid", time.DateOf(sale.IssuedUtc),
                Text(Texts.Sale, sale.OrderNumber, sale.InvoiceNumber), lines, EntrySources.Sale, sale.OrderId);
            if (await BookAsync(entry, cancellationToken))
                booked++;
        }
        return booked;
    }

    /// <summary>
    /// A paid order's lines in the base currency: money received, sales and shipping without the tax, the tax, the
    /// discount, and the cost of the goods (inventory into the cost of goods sold). The money line takes up any rounding.
    /// </summary>
    public static IReadOnlyList<AutomaticLine> SaleLines(SaleSource sale, decimal cost, bool online, string baseCurrency)
    {
        ArgumentNullException.ThrowIfNull(sale);
        decimal shippingTax = 0, goodsTax = sale.Tax;
        if (sale.PricesIncludeTax && sale.TaxRate > 0)
        {
            shippingTax = Math.Min(sale.Tax, Math.Round(sale.Shipping * sale.TaxRate / (100 + sale.TaxRate), Ledger.Decimals, MidpointRounding.AwayFromZero));
            goodsTax = sale.Tax - shippingTax;
        }
        var goods = sale.PricesIncludeTax ? sale.Subtotal - goodsTax : sale.Subtotal;
        var shipping = sale.PricesIncludeTax ? sale.Shipping - shippingTax : sale.Shipping;
        var foreign = sale.Currency != baseCurrency;
        decimal Base(decimal amount) => ToBase(amount, sale.ExchangeRate);

        var sales = Base(goods);
        var shippingIncome = Base(shipping);
        var tax = Base(sale.Tax);
        var discount = Base(sale.Discount);
        var received = sales + shippingIncome + tax - discount;
        return
        [
            new(online ? AccountRoles.Gateways : AccountRoles.Bank, received, 0,
                Currency: foreign ? sale.Currency : null, CurrencyAmount: foreign ? sale.Total : null, ExchangeRate: foreign ? sale.ExchangeRate : null),
            new(AccountRoles.SalesDiscounts, discount, 0),
            new(AccountRoles.Sales, 0, sales),
            new(AccountRoles.ShippingIncome, 0, shippingIncome),
            new(AccountRoles.TaxPayable, 0, tax),
            new(AccountRoles.CostOfGoodsSold, cost, 0),
            new(AccountRoles.Inventory, 0, cost),
        ];
    }

    /// <summary>An amount of an order's currency in the base currency (units per base unit = the rate).</summary>
    public static decimal ToBase(decimal amount, decimal rate) =>
        rate is 1 or <= 0 ? amount : Math.Round(amount / rate, Ledger.Decimals, MidpointRounding.AwayFromZero);

    private async Task<int> DepositsAsync(DateTime from, CancellationToken cancellationToken)
    {
        var before = clock.GetUtcNow().UtcDateTime - DepositDelay;
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.Status == PaymentStatus.Succeeded && p.CompletedUtc >= from && p.CompletedUtc <= before
                        && !db.Invoices.Any(i => i.OrderId == p.OrderId)
                        && !db.JournalEntries.Any(e => e.SourceType == EntrySources.Deposit && e.SourceId == p.Id))
            .OrderBy(p => p.CompletedUtc).Take(BatchSize)
            .Join(db.Orders.IgnoreQueryFilters(), p => p.OrderId, o => o.Id, (p, o) => new { p.Id, p.Amount, p.Currency, p.CompletedUtc, o.Number, o.ExchangeRate })
            .ToListAsync(cancellationToken);
        var booked = 0;
        foreach (var p in payments)
        {
            var amount = ToBase(p.Amount, p.ExchangeRate);
            var foreign = p.Currency != store.Value.Currency;
            var entry = new AutomaticEntry($"payment:{p.Id:N}:deposit", time.DateOf(p.CompletedUtc!.Value), Text(Texts.Deposit, p.Number),
            [
                new(AccountRoles.Gateways, amount, 0, Currency: foreign ? p.Currency : null, CurrencyAmount: foreign ? p.Amount : null, ExchangeRate: foreign ? p.ExchangeRate : null),
                new(AccountRoles.CustomerDeposits, 0, amount),
            ], EntrySources.Deposit, p.Id);
            if (amount > 0 && await BookAsync(entry, cancellationToken))
                booked++;
        }
        return booked;
    }

    private async Task<int> RefundsAsync(DateTime from, CancellationToken cancellationToken)
    {
        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.CreatedUtc >= from && !db.JournalEntries.Any(e => e.SourceType == EntrySources.Refund && e.SourceId == r.Id))
            .OrderBy(r => r.CreatedUtc).Take(BatchSize)
            .Join(db.Orders.IgnoreQueryFilters(), r => r.OrderId, o => o.Id, (r, o) => new
            {
                r.Id, r.Amount, r.PaymentId, r.CreatedUtc, o.Number, o.Currency, o.ExchangeRate,
                Invoiced = db.Invoices.Any(i => i.OrderId == o.Id),
            })
            .ToListAsync(cancellationToken);
        var booked = 0;
        foreach (var r in refunds)
        {
            var amount = ToBase(r.Amount, r.ExchangeRate);
            var foreign = r.Currency != store.Value.Currency;
            // A sale is paid back as a sales return; money of an order that could not take it leaves the deposit.
            var entry = new AutomaticEntry($"refund:{r.Id:N}", time.DateOf(r.CreatedUtc), Text(Texts.Refund, r.Number),
            [
                new(r.Invoiced ? AccountRoles.SalesReturns : AccountRoles.CustomerDeposits, amount, 0),
                new(r.PaymentId is null ? AccountRoles.Bank : AccountRoles.Gateways, 0, amount,
                    Currency: foreign ? r.Currency : null, CurrencyAmount: foreign ? r.Amount : null, ExchangeRate: foreign ? r.ExchangeRate : null),
            ], EntrySources.Refund, r.Id);
            if (amount > 0 && await BookAsync(entry, cancellationToken))
                booked++;
        }
        return booked;
    }

    private static readonly StockMovementKind[] BookedKinds = [StockMovementKind.Receipt, StockMovementKind.Issue, StockMovementKind.Return, StockMovementKind.Adjustment];

    private async Task<int> StockAsync(DateTime from, CancellationToken cancellationToken)
    {
        var movements = await db.StockMovements.AsNoTracking()
            .Where(m => m.CreatedUtc >= from && BookedKinds.Contains(m.Kind) && m.UnitCost != null && m.Quantity != 0
                        && !db.JournalEntries.Any(e => e.SourceType == EntrySources.Stock && e.SourceId == m.Id))
            .OrderBy(m => m.CreatedUtc).Take(BatchSize)
            .ToListAsync(cancellationToken);
        var booked = 0;
        foreach (var movement in movements)
        {
            var lines = StockLines(movement);
            if (lines.Count == 0)
                continue;
            var entry = new AutomaticEntry($"stock:{movement.Id:N}", time.DateOf(movement.CreatedUtc),
                Text(Texts.Stock, KindText(movement.Kind), movement.Reference ?? ""), lines, EntrySources.Stock, movement.Id);
            if (await BookAsync(entry, cancellationToken))
                booked++;
        }
        return booked;
    }

    /// <summary>
    /// A stock movement at its unit cost: a purchase is owed to the supplier, a return comes back out of the cost of
    /// goods sold, issues and corrections are inventory differences. Nothing for a movement worth nothing.
    /// </summary>
    public static IReadOnlyList<AutomaticLine> StockLines(StockMovement movement)
    {
        ArgumentNullException.ThrowIfNull(movement);
        var value = Math.Round(Math.Abs(movement.Quantity) * (movement.UnitCost ?? 0), Ledger.Decimals, MidpointRounding.AwayFromZero);
        if (value <= 0)
            return [];
        var other = movement.Kind switch
        {
            StockMovementKind.Receipt when movement.Reference?.StartsWith("PR-", StringComparison.Ordinal) == true => AccountRoles.Payable,
            StockMovementKind.Return => AccountRoles.CostOfGoodsSold,
            _ => AccountRoles.InventoryDifferences,
        };
        return movement.Quantity > 0
            ? [new(AccountRoles.Inventory, value, 0), new(other, 0, value)]
            : [new(other, value, 0), new(AccountRoles.Inventory, 0, value)];
    }

    private async Task<bool> BookAsync(AutomaticEntry entry, CancellationToken cancellationToken)
    {
        var result = await ledger.PostAutomaticAsync(entry, cancellationToken);
        if (!result.IsSuccess)
            LogNotBooked(logger, entry.SourceKey, result.Error!.Code);
        return result.IsSuccess;
    }

    // ---- Descriptions, in the shop's default language --------------------------------------------------------------

    private enum Texts
    {
        Sale,
        Refund,
        Deposit,
        Stock,
        Opening,
    }

    private static readonly Dictionary<string, Dictionary<Texts, string>> Descriptions = new(StringComparer.Ordinal)
    {
        ["en"] = new() { [Texts.Sale] = "Sale, order {0} (invoice {1})", [Texts.Refund] = "Refund, order {0}", [Texts.Deposit] = "Payment for order {0} that could not take it", [Texts.Stock] = "{0} {1}", [Texts.Opening] = "Opening inventory" },
        ["fa"] = new() { [Texts.Sale] = "فروش، سفارش {0} (فاکتور {1})", [Texts.Refund] = "بازپرداخت، سفارش {0}", [Texts.Deposit] = "پرداختِ سفارش {0} که نتوانست آن را بپذیرد", [Texts.Stock] = "{0} {1}", [Texts.Opening] = "موجودی کالای افتتاحیه" },
        ["de"] = new() { [Texts.Sale] = "Verkauf, Bestellung {0} (Rechnung {1})", [Texts.Refund] = "Erstattung, Bestellung {0}", [Texts.Deposit] = "Zahlung für Bestellung {0}, die sie nicht annehmen konnte", [Texts.Stock] = "{0} {1}", [Texts.Opening] = "Anfangsbestand" },
        ["hy"] = new() { [Texts.Sale] = "Վաճառք, պատվեր {0} (հաշիվ-ապրանքագիր {1})", [Texts.Refund] = "Գումարի վերադարձ, պատվեր {0}", [Texts.Deposit] = "Վճարում {0} պատվերի համար, որը չկարողացավ ընդունել այն", [Texts.Stock] = "{0} {1}", [Texts.Opening] = "Բացման պաշարներ" },
        ["ar"] = new() { [Texts.Sale] = "بيع، الطلب {0} (الفاتورة {1})", [Texts.Refund] = "استرداد، الطلب {0}", [Texts.Deposit] = "دفعة للطلب {0} لم يتمكن من قبولها", [Texts.Stock] = "{0} {1}", [Texts.Opening] = "المخزون الافتتاحي" },
    };

    private static readonly Dictionary<string, Dictionary<StockMovementKind, string>> Kinds = new(StringComparer.Ordinal)
    {
        ["en"] = new() { [StockMovementKind.Receipt] = "Goods received", [StockMovementKind.Issue] = "Goods issued", [StockMovementKind.Return] = "Returned goods", [StockMovementKind.Adjustment] = "Stock correction" },
        ["fa"] = new() { [StockMovementKind.Receipt] = "رسید کالا", [StockMovementKind.Issue] = "حوالهٔ کالا", [StockMovementKind.Return] = "کالای برگشتی", [StockMovementKind.Adjustment] = "اصلاح موجودی" },
        ["de"] = new() { [StockMovementKind.Receipt] = "Wareneingang", [StockMovementKind.Issue] = "Warenausgang", [StockMovementKind.Return] = "Rücknahme", [StockMovementKind.Adjustment] = "Bestandskorrektur" },
        ["hy"] = new() { [StockMovementKind.Receipt] = "Ապրանքի մուտք", [StockMovementKind.Issue] = "Ապրանքի ելք", [StockMovementKind.Return] = "Վերադարձված ապրանք", [StockMovementKind.Adjustment] = "Պաշարի ճշգրտում" },
        ["ar"] = new() { [StockMovementKind.Receipt] = "استلام بضاعة", [StockMovementKind.Issue] = "صرف بضاعة", [StockMovementKind.Return] = "بضاعة مرتجعة", [StockMovementKind.Adjustment] = "تصحيح المخزون" },
    };

    private string Language => Descriptions.ContainsKey(store.Value.DefaultLocale) ? store.Value.DefaultLocale : "en";

    private string Text(Texts text, params object[] values) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, Descriptions[Language][text], values).Trim();

    private string KindText(StockMovementKind kind) => Kinds[Language].GetValueOrDefault(kind, kind.ToString());

    [LoggerMessage(Level = LogLevel.Warning, Message = "The automatic entry {SourceKey} was not booked ({Code}).")]
    private static partial void LogNotBooked(ILogger logger, string sourceKey, string code);
}
