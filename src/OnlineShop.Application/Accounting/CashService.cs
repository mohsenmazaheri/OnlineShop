using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Accounting;

namespace OnlineShop.Application.Accounting;

/// <summary>
/// Cash and bank: expenses, receipts, payments (suppliers, tax, the owner) and transfers between money accounts
/// (a gateway's settlement to the bank, less its fee). Each is booked at once as one posted journal entry
/// (<see cref="CashRules.Lines"/>), saved with it in one transaction; it never changes, and reversing its entry
/// voids it.
/// </summary>
public sealed class CashService(IApplicationDbContext db, LedgerService ledger, ICurrentUser currentUser)
{
    public const int PageSize = 30;

    /// <summary>
    /// Books a cash transaction and its posted journal entry together; refuses a money account that is not an active
    /// cash, bank or gateway account, or a counter account that does not fit the kind (<see cref="CashRules"/>).
    /// </summary>
    public async Task<Result<CashBooked>> CreateAsync(SaveCashRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ids = new[] { request.MoneyAccountId, request.CounterAccountId };
        var accounts = await db.LedgerAccounts.AsNoTracking().Where(a => ids.Contains(a.Id) && a.IsPostable && a.IsActive)
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        if (!accounts.TryGetValue(request.MoneyAccountId, out var money) || !money.IsMoney)
            return AppError.Validation(AccountingErrors.MoneyAccountInvalid, "Choose an active cash, bank or gateway account.");
        if (!accounts.TryGetValue(request.CounterAccountId, out var counter) || !CashRules.IsCounterAllowed(request.Kind, counter.Type, counter.IsMoney))
            return AppError.Validation(AccountingErrors.CounterAccountInvalid, "This account does not fit this kind of transaction.");

        Guid? feeAccount = null;
        if (request.Fee > 0)
        {
            feeAccount = await db.LedgerAccounts.AsNoTracking().Where(a => a.SystemRole == AccountRoles.PaymentFees).Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (feeAccount is null)
                return AppError.Conflict(AccountingErrors.AccountNotFound, $"No account holds the role '{AccountRoles.PaymentFees}'.");
        }

        var transaction = new CashTransaction
        {
            Kind = request.Kind,
            Date = Ledger.ToUtc(request.Date),
            MoneyAccountId = money.Id,
            CounterAccountId = counter.Id,
            Amount = request.Amount,
            Fee = request.Fee,
            Party = Clean(request.Party),
            Reference = Clean(request.Reference),
            Description = request.Description.Trim(),
            ActorUserId = currentUser.UserId,
        };
        var entry = new SourceEntry(request.Date, transaction.Description, CashRules.Lines(request, feeAccount), CashRules.SourceType, transaction.Id);
        db.CashTransactions.Add(transaction);
        // The ledger saves the transaction together with its posted entry (one database transaction).
        var posted = await ledger.PostSourceEntryAsync(entry, id => transaction.EntryId = id, cancellationToken);
        if (!posted.IsSuccess)
        {
            db.ChangeTracker.Clear();
            return posted.Error!;
        }
        return new CashBooked(transaction.Id, posted.Value.Id, posted.Value.Number);
    }

    /// <summary>One page of the cash transactions, newest first, with their accounts and entry numbers.</summary>
    public async Task<CashPage> ListAsync(CashListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = from t in db.CashTransactions.AsNoTracking()
                   join m in db.LedgerAccounts.IgnoreQueryFilters() on t.MoneyAccountId equals m.Id
                   join c in db.LedgerAccounts.IgnoreQueryFilters() on t.CounterAccountId equals c.Id
                   join e in db.JournalEntries on t.EntryId equals e.Id
                   select new { t, m, c, e };
        if (query.From is { } from)
        {
            var fromUtc = Ledger.ToUtc(from);
            rows = rows.Where(r => r.t.Date >= fromUtc);
        }
        if (query.To is { } to)
        {
            var toUtc = Ledger.ToUtc(to);
            rows = rows.Where(r => r.t.Date <= toUtc);
        }
        if (query.Kind is { } kind)
            rows = rows.Where(r => r.t.Kind == kind);
        if (query.AccountId is { } accountId)
            rows = rows.Where(r => r.t.MoneyAccountId == accountId || r.t.CounterAccountId == accountId);
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (long.TryParse(search, out var number))
            {
                rows = rows.Where(r => r.e.Number == number || r.t.Reference == search);
            }
            else
            {
                var term = search.ToLowerInvariant();
                // ToLower() runs in SQL (lower()), not in .NET.
#pragma warning disable CA1304, CA1311, CA1862
                rows = rows.Where(r => r.t.Description.ToLower().Contains(term)
                    || (r.t.Party != null && r.t.Party.ToLower().Contains(term))
                    || (r.t.Reference != null && r.t.Reference.ToLower().Contains(term)));
#pragma warning restore CA1304, CA1311, CA1862
            }
        }
        var page = Math.Max(1, query.Page);
        var total = await rows.CountAsync(cancellationToken);
        var items = await rows.OrderByDescending(r => r.t.Date).ThenByDescending(r => r.e.Number)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(r => new CashRow(
                r.t.Id, r.t.Kind, r.t.Date, r.m.Id, r.m.Code, r.m.Name, r.c.Id, r.c.Code, r.c.Name, r.t.Amount, r.t.Fee,
                r.t.Party, r.t.Reference, r.t.Description, r.e.Id, r.e.Number, r.e.ReversedById != null))
            .ToListAsync(cancellationToken);
        return new CashPage(items.Select(r => r.ToSummary()).ToList(), total, page, PageSize);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>The row as read (the date still a UTC midnight).</summary>
    private sealed record CashRow(
        Guid Id, CashKind Kind, DateTime Date, Guid MoneyId, string MoneyCode, string MoneyName, Guid CounterId, string CounterCode, string CounterName,
        decimal Amount, decimal Fee, string? Party, string? Reference, string Description, Guid EntryId, long? Number, bool Voided)
    {
        public CashSummary ToSummary() => new(
            Id, Kind, Ledger.ToDate(Date), MoneyId, MoneyCode, MoneyName, CounterId, CounterCode, CounterName, Amount, Fee, Party, Reference,
            Description, EntryId, Number, Voided);
    }
}
