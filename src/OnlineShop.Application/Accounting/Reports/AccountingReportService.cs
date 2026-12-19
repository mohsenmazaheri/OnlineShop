using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Accounting;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Accounting;

/// <summary>
/// The books' reports, read from posted entries only (in the base currency): profit and loss, the balance sheet, an
/// account's ledger, sales and tax by day or month, and the stock's value against the inventory account. Periods
/// default to the current month (of the reader's calendar) up to today.
/// </summary>
public sealed class AccountingReportService(IApplicationDbContext db, IOptions<StoreOptions> store, StoreTime time)
{
    /// <summary>An account's ledger shows at most this many lines (its totals count all).</summary>
    public const int MaxLedgerLines = 5000;

    /// <summary>The longest period a report covers (about ten years).</summary>
    public const int MaxDays = 3700;

    private sealed record PostedLine(Guid AccountId, DateTime Date, decimal Debit, decimal Credit, string? SourceType, Guid EntryId);

    private DateOnly Today => time.Today;

    private string Currency => store.Value.Currency;

    /// <summary>The asked period, or null when it is backwards or too long.</summary>
    public (DateOnly From, DateOnly To)? Period(ReportQuery query, string? locale)
    {
        ArgumentNullException.ThrowIfNull(query);
        var to = query.To ?? Today;
        var from = query.From ?? ReportPeriods.MonthStart(to, locale ?? store.Value.DefaultLocale);
        return from > to || to.DayNumber - from.DayNumber > MaxDays ? null : (from, to);
    }

    private static AppError PeriodInvalid() => AppError.Validation(AccountingErrors.PeriodInvalid, "Choose a period that starts before it ends (at most ten years).");

    /// <summary>Income and expenses of the period (posted lines only); the period's months follow the locale's calendar.</summary>
    public async Task<Result<ProfitAndLoss>> ProfitAndLossAsync(ReportQuery query, string? locale = null, CancellationToken cancellationToken = default)
    {
        if (Period(query, locale) is not { } period)
            return PeriodInvalid();
        var accounts = await AccountsAsync(cancellationToken);
        var sums = Sums(await LinesAsync(period.From, period.To, null, cancellationToken));
        var income = Statement(accounts, AccountType.Income, sums);
        var expenses = Statement(accounts, AccountType.Expense, sums);
        var totalIncome = Roots(income);
        var totalExpenses = Roots(expenses);
        var cogs = accounts.FirstOrDefault(a => a.SystemRole == AccountRoles.CostOfGoodsSold) is { } c ? Side(AccountType.Expense, sums.GetValueOrDefault(c.Id)) : 0;
        return new ProfitAndLoss(period.From, period.To, Currency, income, totalIncome, expenses, totalExpenses, cogs, totalIncome - cogs, totalIncome - totalExpenses);
    }

    /// <summary>
    /// Balances of assets, liabilities and equity at the end of <paramref name="asOf"/> (today by default); the profit
    /// not yet closed into equity is shown as its own line, so the two sides agree.
    /// </summary>
    public async Task<BalanceSheet> BalanceSheetAsync(DateOnly? asOf = null, CancellationToken cancellationToken = default)
    {
        var day = asOf ?? Today;
        var accounts = await AccountsAsync(cancellationToken);
        var sums = Sums(await LinesAsync(null, day, null, cancellationToken));
        var assets = Statement(accounts, AccountType.Asset, sums);
        var liabilities = Statement(accounts, AccountType.Liability, sums);
        var equity = Statement(accounts, AccountType.Equity, sums);
        var profit = Roots(Statement(accounts, AccountType.Income, sums)) - Roots(Statement(accounts, AccountType.Expense, sums));
        var (totalAssets, totalLiabilities, totalEquity) = (Roots(assets), Roots(liabilities), Roots(equity) + profit);
        return new BalanceSheet(day, Currency, assets, totalAssets, liabilities, totalLiabilities, equity, profit, totalEquity, totalAssets == totalLiabilities + totalEquity);
    }

    /// <summary>An account's posted lines in the period with the running balance; a header's covers all its accounts.</summary>
    public async Task<Result<AccountLedger>> LedgerAsync(Guid accountId, ReportQuery query, string? locale = null, CancellationToken cancellationToken = default)
    {
        if (Period(query, locale) is not { } period)
            return PeriodInvalid();
        var accounts = await AccountsAsync(cancellationToken);
        if (accounts.FirstOrDefault(a => a.Id == accountId) is not { } account)
            return AppError.NotFound(AccountingErrors.AccountNotFound, "Account not found.");
        var ids = SelfAndBelow(accounts, accountId);
        decimal Balance(decimal debit, decimal credit) => Ledger.Balance(account.Type, account.IsContra, debit, credit);

        var before = await LinesAsync(null, period.From.AddDays(-1), ids, cancellationToken);
        var opening = Balance(before.Sum(l => l.Debit), before.Sum(l => l.Credit));
        var (fromUtc, toUtc) = (Ledger.ToUtc(period.From), Ledger.ToUtc(period.To));
        var rows = await db.JournalLines.AsNoTracking().Where(l => ids.Contains(l.AccountId))
            .Join(db.JournalEntries.Where(e => e.Status == JournalEntryStatus.Posted && e.Date >= fromUtc && e.Date <= toUtc), l => l.EntryId, e => e.Id,
                (l, e) => new { e.Id, e.Number, e.Date, e.Description, l.Memo, l.Debit, l.Credit, l.LineNumber })
            .OrderBy(r => r.Date).ThenBy(r => r.Number).ThenBy(r => r.LineNumber)
            .ToListAsync(cancellationToken);
        var lines = new List<AccountLedgerLine>(Math.Min(rows.Count, MaxLedgerLines));
        decimal debit = 0, credit = 0;
        foreach (var row in rows)
        {
            debit += row.Debit;
            credit += row.Credit;
            if (lines.Count < MaxLedgerLines)
                lines.Add(new(row.Id, row.Number, Ledger.ToDate(row.Date), row.Description, row.Memo, row.Debit, row.Credit, opening + Balance(debit, credit)));
        }
        return new AccountLedger(account.Id, account.Code, account.Name, account.Type, period.From, period.To, Currency, opening, lines, debit, credit,
            opening + Balance(debit, credit), rows.Count > MaxLedgerLines);
    }

    /// <summary>Sales by day or month from the sales, shipping, discount, return, cost and tax accounts (only rows with activity).</summary>
    public async Task<Result<SalesReport>> SalesAsync(ReportQuery query, string? locale = null, CancellationToken cancellationToken = default)
    {
        if (Period(query, locale) is not { } period)
            return PeriodInvalid();
        var grouping = query.GroupBy ?? ReportGrouping.Month;
        var calendar = locale ?? store.Value.DefaultLocale;
        var roles = await RoleIdsAsync(cancellationToken);
        var wanted = new[] { AccountRoles.Sales, AccountRoles.ShippingIncome, AccountRoles.SalesDiscounts, AccountRoles.SalesReturns, AccountRoles.CostOfGoodsSold, AccountRoles.TaxPayable }
            .Where(roles.ContainsKey).Select(r => roles[r]).ToList();
        var lines = await LinesAsync(period.From, period.To, wanted, cancellationToken);
        var rows = lines.GroupBy(l => ReportPeriods.Bucket(Ledger.ToDate(l.Date), calendar, grouping))
            .OrderBy(g => g.Key.Start)
            .Select(g => SalesRowOf(g.Key.Start, g.Key.End, g.ToList(), roles))
            .ToList();
        var total = SalesRowOf(period.From, period.To, lines, roles);
        return new SalesReport(period.From, period.To, Currency, grouping, rows, total);
    }

    private static SalesRow SalesRowOf(DateOnly start, DateOnly end, List<PostedLine> lines, Dictionary<string, Guid> roles)
    {
        decimal Credit(string role, Func<PostedLine, bool>? only = null) =>
            roles.TryGetValue(role, out var id) ? lines.Where(l => l.AccountId == id && (only is null || only(l))).Sum(l => l.Credit - l.Debit) : 0;
        var (sales, shipping) = (Credit(AccountRoles.Sales), Credit(AccountRoles.ShippingIncome));
        var (discounts, returns, cost) = (-Credit(AccountRoles.SalesDiscounts), -Credit(AccountRoles.SalesReturns), -Credit(AccountRoles.CostOfGoodsSold));
        var tax = Credit(AccountRoles.TaxPayable, l => l.SourceType == EntrySources.Sale);
        var invoices = lines.Where(l => l.SourceType == EntrySources.Sale).Select(l => l.EntryId).Distinct().Count();
        var net = sales + shipping - discounts - returns;
        return new SalesRow(start, end, invoices, sales, shipping, discounts, returns, net, cost, net - cost, tax);
    }

    /// <summary>The tax payable account by day or month: collected, paid and what is owed after each row.</summary>
    public async Task<Result<TaxReport>> TaxAsync(ReportQuery query, string? locale = null, CancellationToken cancellationToken = default)
    {
        if (Period(query, locale) is not { } period)
            return PeriodInvalid();
        var grouping = query.GroupBy ?? ReportGrouping.Month;
        var calendar = locale ?? store.Value.DefaultLocale;
        var roles = await RoleIdsAsync(cancellationToken);
        if (!roles.TryGetValue(AccountRoles.TaxPayable, out var tax))
            return new TaxReport(period.From, period.To, Currency, grouping, 0, [], 0, 0, 0);
        var before = await LinesAsync(null, period.From.AddDays(-1), [tax], cancellationToken);
        var opening = before.Sum(l => l.Credit - l.Debit);
        var lines = await LinesAsync(period.From, period.To, [tax], cancellationToken);
        var balance = opening;
        var rows = new List<TaxRow>();
        foreach (var group in lines.GroupBy(l => ReportPeriods.Bucket(Ledger.ToDate(l.Date), calendar, grouping)).OrderBy(g => g.Key.Start))
        {
            var (collected, paid) = (group.Sum(l => l.Credit), group.Sum(l => l.Debit));
            balance += collected - paid;
            rows.Add(new TaxRow(group.Key.Start, group.Key.End, collected, paid, balance));
        }
        return new TaxReport(period.From, period.To, Currency, grouping, opening, rows, lines.Sum(l => l.Credit), lines.Sum(l => l.Debit), balance);
    }

    /// <summary>Every item in stock now (products without variants, and variants) at its average cost, against the inventory account today.</summary>
    public async Task<InventoryValueReport> InventoryValueAsync(string? locale = null, CancellationToken cancellationToken = default)
    {
        var language = store.Value.ContentLocale(locale);
        var products = await db.Products.AsNoTracking().Where(p => !p.Variants.Any() && p.Stock != 0)
            .Select(p => new { ItemId = p.Id, p.PublicNumber, Name = p.Translations.Where(t => t.Locale == language).Select(t => t.Name).FirstOrDefault() ?? p.Name, Sku = p.SKU, p.Stock })
            .ToListAsync(cancellationToken);
        var variants = await db.ProductVariants.AsNoTracking().Where(v => !v.Product.IsDeleted && v.Stock != 0)
            .Select(v => new
            {
                ItemId = v.Id, v.Product.PublicNumber,
                Name = v.Product.Translations.Where(t => t.Locale == language).Select(t => t.Name).FirstOrDefault() ?? v.Product.Name, v.Sku, v.Stock,
            })
            .ToListAsync(cancellationToken);
        var items = products.Select(p => (p.ItemId, p.PublicNumber, p.Name, p.Sku, p.Stock))
            .Concat(variants.Select(v => (v.ItemId, v.PublicNumber, v.Name, v.Sku, v.Stock))).ToList();
        var ids = items.Select(i => i.ItemId).ToList();
        var costs = await db.StockItems.AsNoTracking().Where(i => ids.Contains(i.ItemId)).ToDictionaryAsync(i => i.ItemId, i => i.AverageCost, cancellationToken);
        var rows = items
            .Select(i => (Item: i, Cost: costs.GetValueOrDefault(i.ItemId)))
            .Select(x => new InventoryValueRow(x.Item.ItemId, x.Item.PublicNumber, x.Item.Name, x.Item.Sku, x.Item.Stock, x.Cost,
                x.Cost is { } cost ? Math.Round(x.Item.Stock * cost, Ledger.Decimals, MidpointRounding.AwayFromZero) : 0))
            .OrderBy(r => r.ProductNumber).ThenBy(r => r.Sku, StringComparer.Ordinal)
            .ToList();

        var roles = await RoleIdsAsync(cancellationToken);
        decimal books = 0;
        if (roles.TryGetValue(AccountRoles.Inventory, out var inventory))
        {
            var lines = await LinesAsync(null, Today, [inventory], cancellationToken);
            books = lines.Sum(l => l.Debit - l.Credit);
        }
        var value = rows.Sum(r => r.Value);
        return new InventoryValueReport(Currency, rows, rows.Sum(r => r.Quantity), value, rows.Count(r => r.AverageCost is null), books, value - books);
    }

    // ---- Shared ---------------------------------------------------------------------------------------------------

    private async Task<List<LedgerAccount>> AccountsAsync(CancellationToken cancellationToken) =>
        await db.LedgerAccounts.AsNoTracking().ToListAsync(cancellationToken);

    private async Task<Dictionary<string, Guid>> RoleIdsAsync(CancellationToken cancellationToken) =>
        await db.LedgerAccounts.AsNoTracking().Where(a => a.SystemRole != null).ToDictionaryAsync(a => a.SystemRole!, a => a.Id, cancellationToken);

    /// <summary>Posted lines dated in the period (open ends: no limit), of some accounts or all.</summary>
    private async Task<List<PostedLine>> LinesAsync(DateOnly? from, DateOnly? to, IReadOnlyCollection<Guid>? accounts, CancellationToken cancellationToken)
    {
        var entries = db.JournalEntries.AsNoTracking().Where(e => e.Status == JournalEntryStatus.Posted);
        if (from is { } start)
        {
            var fromUtc = Ledger.ToUtc(start);
            entries = entries.Where(e => e.Date >= fromUtc);
        }
        if (to is { } end)
        {
            var toUtc = Ledger.ToUtc(end);
            entries = entries.Where(e => e.Date <= toUtc);
        }
        var lines = db.JournalLines.AsNoTracking();
        if (accounts is not null)
            lines = lines.Where(l => accounts.Contains(l.AccountId));
        return await lines.Join(entries, l => l.EntryId, e => e.Id, (l, e) => new PostedLine(l.AccountId, e.Date, l.Debit, l.Credit, e.SourceType, e.Id))
            .ToListAsync(cancellationToken);
    }

    private static Dictionary<Guid, (decimal Debit, decimal Credit)> Sums(IEnumerable<PostedLine> lines) =>
        lines.GroupBy(l => l.AccountId).ToDictionary(g => g.Key, g => (g.Sum(l => l.Debit), g.Sum(l => l.Credit)));

    /// <summary>The amount on a statement's side: debits less credits for assets and expenses, the other way for the rest (contra accounts come out negative).</summary>
    public static decimal Side(AccountType type, (decimal Debit, decimal Credit) sum) =>
        type is AccountType.Asset or AccountType.Expense ? sum.Debit - sum.Credit : sum.Credit - sum.Debit;

    /// <summary>
    /// The accounts of one kind as a tree in code order, each with its own amount plus its accounts' (headers add up);
    /// only branches where something was posted.
    /// </summary>
    public static IReadOnlyList<StatementLine> Statement(IReadOnlyList<LedgerAccount> accounts, AccountType type, IReadOnlyDictionary<Guid, (decimal Debit, decimal Credit)> sums)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(sums);
        var ofType = accounts.Where(a => a.Type == type).ToList();
        var known = ofType.Select(a => a.Id).ToHashSet();
        var children = ofType.ToLookup(a => a.ParentId);
        var result = new List<StatementLine>();

        (decimal Amount, bool Used) Visit(LedgerAccount account, int depth)
        {
            var index = result.Count;
            result.Add(null!);
            var used = sums.TryGetValue(account.Id, out var own);
            var amount = used ? Side(type, own) : 0;
            foreach (var child in children[account.Id].OrderBy(c => c.Code, StringComparer.Ordinal))
            {
                var (childAmount, childUsed) = Visit(child, depth + 1);
                amount += childAmount;
                used |= childUsed;
            }
            if (used)
                result[index] = new StatementLine(account.Id, account.Code, account.Name, depth, !account.IsPostable, amount);
            else
                result.RemoveRange(index, result.Count - index);
            return (amount, used);
        }

        foreach (var root in ofType.Where(a => a.ParentId is null || !known.Contains(a.ParentId.Value)).OrderBy(a => a.Code, StringComparer.Ordinal))
            Visit(root, 0);
        return result;
    }

    /// <summary>The total of a statement: its top-level lines.</summary>
    private static decimal Roots(IReadOnlyList<StatementLine> lines) => lines.Where(l => l.Depth == 0).Sum(l => l.Amount);

    private static List<Guid> SelfAndBelow(IReadOnlyList<LedgerAccount> accounts, Guid id)
    {
        var children = accounts.ToLookup(a => a.ParentId);
        var result = new List<Guid>();
        var pending = new Stack<Guid>([id]);
        while (pending.TryPop(out var next))
        {
            result.Add(next);
            foreach (var child in children[next])
                pending.Push(child.Id);
        }
        return result;
    }
}
