using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Accounting;
using OnlineShop.Application.Settings;

namespace OnlineShop.Application.Accounting;

/// <summary>
/// The books: the chart of accounts and the double-entry journal, in the shop's base currency.
/// <list type="bullet">
/// <item>Staff write draft entries, change or delete them, and post them. Posting checks that debits equal credits,
/// that every account takes lines and is active, and that the date is after the closed period; it gives the next
/// number of one unbroken sequence. A posted entry never changes: a mistake is undone by a reversing entry.</item>
/// <item>The shop's own entries (<see cref="PostAutomaticAsync"/>) name accounts by role and are booked at most once
/// per source; one dated in a closed period is booked on the first open day.</item>
/// </list>
/// </summary>
public sealed class LedgerService(IApplicationDbContext db, ICurrentUser currentUser, IOptions<StoreOptions> store, TimeProvider clock, StoreTime time)
{
    public const int PageSize = 30;

    private sealed record AccountSum(Guid AccountId, decimal Debit, decimal Credit);

    private DateOnly Today => time.Today;

    // ---- Chart of accounts --------------------------------------------------------------------------------------

    /// <summary>A new shop's chart (<see cref="DefaultChart"/>), named in its default language. Nothing when accounts exist.</summary>
    public async Task EnsureDefaultChartAsync(CancellationToken cancellationToken = default)
    {
        if (await db.LedgerAccounts.IgnoreQueryFilters().AnyAsync(cancellationToken))
            return;
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var template in DefaultChart.Accounts)
        {
            var account = new LedgerAccount
            {
                Code = template.Code,
                Name = DefaultChart.NameIn(template, store.Value.DefaultLocale),
                Type = template.Type,
                ParentId = template.Parent is null ? null : ids[template.Parent],
                IsPostable = template.IsPostable,
                SystemRole = template.Role,
                IsContra = template.IsContra,
                IsMoney = AccountRoles.IsMoney(template.Role),
            };
            ids[template.Code] = account.Id;
            db.LedgerAccounts.Add(account);
        }
        // The shop books its own entries from now on; what happened before is the opening balance.
        if (!await db.AccountingSettings.AnyAsync(cancellationToken))
            db.AccountingSettings.Add(new AccountingSettings { AutomaticFrom = clock.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The chart in tree order with what was posted up to <paramref name="asOf"/> (headers add up their children).</summary>
    public async Task<IReadOnlyList<AccountView>> AccountsAsync(DateOnly? asOf = null, CancellationToken cancellationToken = default)
    {
        var accounts = await db.LedgerAccounts.AsNoTracking().ToListAsync(cancellationToken);
        var sums = (await SumsAsync(asOf, cancellationToken)).ToDictionary(s => s.AccountId);
        var children = accounts.ToLookup(a => a.ParentId);
        var result = new List<AccountView>();

        (decimal Debit, decimal Credit) Visit(LedgerAccount account, int depth)
        {
            var index = result.Count;
            result.Add(null!);
            var own = sums.GetValueOrDefault(account.Id);
            decimal debit = own?.Debit ?? 0, credit = own?.Credit ?? 0;
            foreach (var child in children[account.Id].OrderBy(c => c.Code, StringComparer.Ordinal))
            {
                var (d, c) = Visit(child, depth + 1);
                debit += d;
                credit += c;
            }
            result[index] = new AccountView(account.Id, account.Code, account.Name, account.Type, account.ParentId, account.IsPostable, account.IsActive,
                account.IsContra, account.SystemRole, depth, debit, credit, Ledger.Balance(account.Type, account.IsContra, debit, credit), account.IsMoney);
            return (debit, credit);
        }

        var known = accounts.Select(a => a.Id).ToHashSet();
        foreach (var root in accounts.Where(a => a.ParentId is null || !known.Contains(a.ParentId.Value)).OrderBy(a => a.Code, StringComparer.Ordinal))
            Visit(root, 0);
        return result;
    }

    /// <summary>Adds an account to the chart (unique code; a child sits under a header of the same type).</summary>
    public async Task<Result<Guid>> CreateAccountAsync(SaveAccountRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var account = new LedgerAccount();
        var error = await ApplyAsync(account, request, isNew: true, cancellationToken);
        if (error is not null)
            return error;
        db.LedgerAccounts.Add(account);
        await db.SaveChangesAsync(cancellationToken);
        return account.Id;
    }

    /// <summary>Changes an account with the same rules as creating one.</summary>
    public async Task<Result<Guid>> UpdateAccountAsync(Guid id, SaveAccountRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var account = await db.LedgerAccounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (account is null)
            return AppError.NotFound(AccountingErrors.AccountNotFound, "Account not found.");
        var error = await ApplyAsync(account, request, isNew: false, cancellationToken);
        if (error is not null)
            return error;
        await db.SaveChangesAsync(cancellationToken);
        return account.Id;
    }

    /// <summary>Only an account nothing was booked to, without sub-accounts and not used by the shop's own entries.</summary>
    public async Task<Result<bool>> DeleteAccountAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var account = await db.LedgerAccounts.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (account is null)
            return AppError.NotFound(AccountingErrors.AccountNotFound, "Account not found.");
        if (account.SystemRole is not null)
            return AppError.Conflict(AccountingErrors.AccountSystem, "The shop's own entries use this account.");
        if (await HasLinesAsync(id, cancellationToken) || await db.LedgerAccounts.AnyAsync(a => a.ParentId == id, cancellationToken))
            return AppError.Conflict(AccountingErrors.AccountUsed, "The account has entries or sub-accounts.");
        db.LedgerAccounts.Remove(account);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<AppError?> ApplyAsync(LedgerAccount account, SaveAccountRequest request, bool isNew, CancellationToken cancellationToken)
    {
        var code = request.Code.Trim();
        if (await db.LedgerAccounts.AnyAsync(a => a.Code == code && a.Id != account.Id, cancellationToken))
            return AppError.Conflict(AccountingErrors.CodeExists, "Another account has this number.");
        if (request.ParentId is { } parentId)
        {
            var parent = await db.LedgerAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == parentId, cancellationToken);
            // A sub-account sits under a header of the same kind, never under itself or its own sub-accounts.
            if (parent is null || parent.IsPostable || parent.Type != request.Type || await IsSelfOrBelowAsync(parentId, account.Id, cancellationToken))
                return AppError.Validation(AccountingErrors.ParentInvalid, "Choose a header account of the same kind.");
        }
        if (!isNew)
        {
            var used = await HasLinesAsync(account.Id, cancellationToken);
            var hasChildren = await db.LedgerAccounts.AnyAsync(a => a.ParentId == account.Id, cancellationToken);
            // What was booked keeps its meaning: the kind and side stay; an account with entries stays postable; one with sub-accounts stays a header.
            if ((used && (request.Type != account.Type || request.IsContra != account.IsContra || !request.IsPostable))
                || (hasChildren && (request.IsPostable || request.Type != account.Type)))
                return AppError.Conflict(AccountingErrors.AccountUsed, "The account has entries or sub-accounts.");
            if (account.SystemRole is not null && !request.IsActive)
                return AppError.Conflict(AccountingErrors.AccountSystem, "The shop's own entries use this account.");
        }
        account.Code = code;
        account.Name = request.Name.Trim();
        account.Type = request.Type;
        account.ParentId = request.ParentId;
        account.IsPostable = request.IsPostable;
        account.IsActive = request.IsActive;
        account.IsContra = request.IsContra;
        // The shop's cash, bank and gateway accounts stay money accounts.
        account.IsMoney = (request.IsMoney || AccountRoles.IsMoney(account.SystemRole)) && request.Type == AccountType.Asset && request.IsPostable;
        return null;
    }

    private async Task<bool> IsSelfOrBelowAsync(Guid candidate, Guid account, CancellationToken cancellationToken)
    {
        var parents = await db.LedgerAccounts.AsNoTracking().Select(a => new { a.Id, a.ParentId }).ToDictionaryAsync(a => a.Id, a => a.ParentId, cancellationToken);
        for (Guid? at = candidate; at is { } id; at = parents.GetValueOrDefault(id))
        {
            if (id == account)
                return true;
        }
        return false;
    }

    private Task<bool> HasLinesAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.JournalLines.AnyAsync(l => l.AccountId == accountId, cancellationToken);

    // ---- Journal --------------------------------------------------------------------------------------------------

    /// <summary>Saves staff's entry as a draft: not in the books (and not numbered) until it is posted.</summary>
    public async Task<Result<Guid>> CreateDraftAsync(SaveEntryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await CheckLinesAsync(request.Lines, cancellationToken) is { } error)
            return error;
        var entry = new JournalEntry { Date = Ledger.ToUtc(request.Date), Description = request.Description.Trim(), ActorUserId = currentUser.UserId };
        db.JournalEntries.Add(entry);
        AddLines(entry, request.Lines);
        await db.SaveChangesAsync(cancellationToken);
        return entry.Id;
    }

    /// <summary>Replaces a draft's date, description and lines; a posted entry answers <c>accounting.not_draft</c>.</summary>
    public async Task<Result<Guid>> UpdateDraftAsync(Guid id, SaveEntryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var entry = await db.JournalEntries.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (entry is null)
            return AppError.NotFound(AccountingErrors.EntryNotFound, "Entry not found.");
        if (entry.Status != JournalEntryStatus.Draft)
            return AppError.Conflict(AccountingErrors.NotDraft, "A posted entry never changes; reverse it instead.");
        if (await CheckLinesAsync(request.Lines, cancellationToken) is { } error)
            return error;
        await DeleteLinesAsync(id, cancellationToken);
        entry.Date = Ledger.ToUtc(request.Date);
        entry.Description = request.Description.Trim();
        AddLines(entry, request.Lines);
        await db.SaveChangesAsync(cancellationToken);
        return entry.Id;
    }

    /// <summary>Deletes a draft for good (it never was in the books); a posted entry is reversed instead.</summary>
    public async Task<Result<bool>> DeleteDraftAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var status = await db.JournalEntries.Where(e => e.Id == id).Select(e => (JournalEntryStatus?)e.Status).FirstOrDefaultAsync(cancellationToken);
        if (status is null)
            return AppError.NotFound(AccountingErrors.EntryNotFound, "Entry not found.");
        if (status != JournalEntryStatus.Draft)
            return AppError.Conflict(AccountingErrors.NotDraft, "A posted entry never changes; reverse it instead.");
        await DeleteLinesAsync(id, cancellationToken);
        await db.JournalEntries.Where(e => e.Id == id && e.Status == JournalEntryStatus.Draft).ExecuteDeleteAsync(cancellationToken);
        return true;
    }

    /// <summary>A draft's lines go for good (drafts keep no history), also from what this context still holds.</summary>
    private async Task DeleteLinesAsync(Guid entryId, CancellationToken cancellationToken)
    {
        await db.JournalLines.Where(l => l.EntryId == entryId).ExecuteDeleteAsync(cancellationToken);
        foreach (var tracked in db.ChangeTracker.Entries<JournalLine>().Where(e => e.Entity.EntryId == entryId).ToList())
            tracked.State = EntityState.Detached;
        // The entry this context holds must not keep the old lines in its collection either.
        foreach (var entry in db.ChangeTracker.Entries<JournalEntry>().Where(e => e.Entity.Id == entryId))
            entry.Entity.Lines.Clear();
    }

    /// <summary>Puts a draft into the books: balanced, open accounts, after the closed period; it gets its number.</summary>
    public async Task<Result<long>> PostDraftAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entry = await db.JournalEntries.Include(e => e.Lines).FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (entry is null)
            return AppError.NotFound(AccountingErrors.EntryNotFound, "Entry not found.");
        if (entry.Status != JournalEntryStatus.Draft)
            return AppError.Conflict(AccountingErrors.NotDraft, "The entry was posted already.");
        if (!Ledger.IsBalanced(entry.Lines.Select(l => (l.Debit, l.Credit))))
            return AppError.Validation(AccountingErrors.Unbalanced, "Debits and credits must be equal.");
        if (await CheckAccountsAsync(entry.Lines.Select(l => l.AccountId), cancellationToken) is { } error)
            return error;
        if (await LockedUntilAsync(cancellationToken) is { } locked && Ledger.ToDate(entry.Date) <= locked)
            return AppError.Validation(AccountingErrors.DateLocked, "The date is in a closed period.");
        return await PostAsync(entry, cancellationToken);
    }

    /// <summary>Undoes a posted entry with a new one of the opposite lines (on the given date, today by default).</summary>
    public async Task<Result<long>> ReverseAsync(Guid id, ReverseEntryRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var original = await db.JournalEntries.AsNoTracking().Include(e => e.Lines).FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (original is null)
            return AppError.NotFound(AccountingErrors.EntryNotFound, "Entry not found.");
        if (original.Status != JournalEntryStatus.Posted)
            return AppError.Conflict(AccountingErrors.NotDraft, "Only a posted entry is reversed; delete a draft.");
        if (original.ReversedById is not null || original.ReversesId is not null)
            return AppError.Conflict(AccountingErrors.AlreadyReversed, "The entry was reversed already (or is a reversal).");
        var date = request.Date ?? Today;
        if (date < Ledger.ToDate(original.Date) || (await LockedUntilAsync(cancellationToken) is { } locked && date <= locked))
            return AppError.Validation(AccountingErrors.DateLocked, "The date is in a closed period or before the entry.");

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var reversal = new JournalEntry
        {
            Date = Ledger.ToUtc(date),
            Description = $"Reversal of #{original.Number}{(reason is null ? "" : $": {reason}")}",
            ReversesId = original.Id,
            ActorUserId = currentUser.UserId,
        };
        db.JournalEntries.Add(reversal);
        var number = 1;
        foreach (var line in original.Lines.OrderBy(l => l.LineNumber))
        {
            db.JournalLines.Add(new JournalLine
            {
                EntryId = reversal.Id, AccountId = line.AccountId, LineNumber = number++, Debit = line.Credit, Credit = line.Debit, Memo = line.Memo,
                Currency = line.Currency, CurrencyAmount = line.CurrencyAmount, ExchangeRate = line.ExchangeRate,
            });
        }
        return await PostAsync(reversal, cancellationToken, async ct =>
        {
            // Claim the original: two people reversing at once book one reversal.
            var claimed = await db.JournalEntries.Where(e => e.Id == original.Id && e.ReversedById == null)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.ReversedById, reversal.Id), ct);
            return claimed == 1 ? null : AppError.Conflict(AccountingErrors.AlreadyReversed, "The entry was reversed meanwhile.");
        });
    }

    /// <summary>
    /// Books one of the shop's own entries (accounts by role), at most once per source key: a second call answers the
    /// first entry's number. A date in a closed period moves to the first open day.
    /// </summary>
    public async Task<Result<long>> PostAutomaticAsync(AutomaticEntry automatic, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(automatic);
        var existing = await db.JournalEntries.AsNoTracking().Where(e => e.SourceKey == automatic.SourceKey).Select(e => e.Number).FirstOrDefaultAsync(cancellationToken);
        if (existing is { } number)
            return number;
        var lines = automatic.Lines.Where(l => l.Debit != 0 || l.Credit != 0).ToList();
        if (lines.Any(l => !Ledger.IsValidAmounts(l.Debit, l.Credit)) || !Ledger.IsBalanced(lines.Select(l => (l.Debit, l.Credit))))
            return AppError.Validation(AccountingErrors.Unbalanced, "The automatic entry does not balance.");
        var roles = lines.Select(l => l.Role).Distinct().ToList();
        var accounts = await db.LedgerAccounts.AsNoTracking().Where(a => a.SystemRole != null && roles.Contains(a.SystemRole))
            .ToDictionaryAsync(a => a.SystemRole!, a => a.Id, cancellationToken);
        if (roles.FirstOrDefault(r => !accounts.ContainsKey(r)) is { } missing)
            return AppError.Conflict(AccountingErrors.AccountNotFound, $"No account holds the role '{missing}'.");

        var date = automatic.Date;
        if (await LockedUntilAsync(cancellationToken) is { } locked && date <= locked)
            date = locked.AddDays(1);
        var entry = new JournalEntry
        {
            Date = Ledger.ToUtc(date), Description = automatic.Description, SourceKey = automatic.SourceKey, SourceType = automatic.SourceType, SourceId = automatic.SourceId,
        };
        db.JournalEntries.Add(entry);
        var lineNumber = 1;
        foreach (var line in lines)
        {
            db.JournalLines.Add(new JournalLine
            {
                EntryId = entry.Id, AccountId = accounts[line.Role], LineNumber = lineNumber++, Debit = line.Debit, Credit = line.Credit, Memo = line.Memo,
                Currency = line.Currency, CurrencyAmount = line.CurrencyAmount, ExchangeRate = line.ExchangeRate,
            });
        }
        try
        {
            return await PostAsync(entry, cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The same source was booked at this moment by another request (unique key): answer that entry.
            db.ChangeTracker.Clear();
            var booked = await db.JournalEntries.AsNoTracking().Where(e => e.SourceKey == automatic.SourceKey).Select(e => e.Number).FirstOrDefaultAsync(cancellationToken);
            if (booked is { } n)
                return n;
            throw;
        }
    }

    /// <summary>
    /// Books staff's entry for something recorded elsewhere (a cash transaction) at once: balanced, active postable
    /// accounts, after the closed period. Whatever else this context tracks (the source itself) is saved with it, in
    /// the same transaction.
    /// </summary>
    /// <param name="beforeSave">Gets the new entry's id before anything is saved (the source points to it).</param>
    public async Task<Result<PostedEntry>> PostSourceEntryAsync(SourceEntry source, Action<Guid>? beforeSave = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var lines = source.Lines;
        if (!lines.All(Ledger.IsValidLine) || !Ledger.IsBalanced(lines.Select(l => (l.Debit, l.Credit))))
            return AppError.Validation(AccountingErrors.Unbalanced, "Debits and credits must be equal.");
        if (await CheckAccountsAsync(lines.Select(l => l.AccountId), cancellationToken) is { } error)
            return error;
        if (await LockedUntilAsync(cancellationToken) is { } locked && source.Date <= locked)
            return AppError.Validation(AccountingErrors.DateLocked, "The date is in a closed period.");
        var entry = new JournalEntry
        {
            Date = Ledger.ToUtc(source.Date), Description = source.Description.Trim(), SourceType = source.SourceType, SourceId = source.SourceId,
            ActorUserId = currentUser.UserId,
        };
        db.JournalEntries.Add(entry);
        AddLines(entry, lines);
        beforeSave?.Invoke(entry.Id);
        var posted = await PostAsync(entry, cancellationToken);
        return posted.IsSuccess ? new PostedEntry(entry.Id, posted.Value) : posted.Error!;
    }

    /// <summary>
    /// Gives the entry the next number and marks it posted, in one transaction (the unique index refuses a number taken
    /// meanwhile; the next try takes the following one).
    /// </summary>
    private async Task<Result<long>> PostAsync(JournalEntry entry, CancellationToken cancellationToken, Func<CancellationToken, Task<AppError?>>? before = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var result = await db.InTransactionAsync<long>(async () =>
                {
                    if (before is not null && await before(cancellationToken) is { } error)
                        return error;
                    var number = (await db.JournalEntries.MaxAsync(e => e.Number, cancellationToken) ?? 0) + 1;
                    entry.Number = number;
                    entry.Status = JournalEntryStatus.Posted;
                    entry.PostedUtc = clock.GetUtcNow().UtcDateTime;
                    await db.SaveChangesAsync(cancellationToken);
                    return number;
                }, cancellationToken);
                db.ChangeTracker.Clear();
                return result;
            }
            catch (DbUpdateException) when (attempt < 3 && entry.SourceKey is null)
            {
                entry.Number = null;
                entry.Status = JournalEntryStatus.Draft;
            }
        }
    }

    private void AddLines(JournalEntry entry, IReadOnlyList<JournalLineInput> lines)
    {
        var number = 1;
        foreach (var line in lines)
        {
            db.JournalLines.Add(new JournalLine
            {
                EntryId = entry.Id, AccountId = line.AccountId, LineNumber = number++, Debit = line.Debit, Credit = line.Credit,
                Memo = string.IsNullOrWhiteSpace(line.Memo) ? null : line.Memo.Trim(),
            });
        }
    }

    private async Task<AppError?> CheckLinesAsync(IReadOnlyList<JournalLineInput> lines, CancellationToken cancellationToken)
    {
        if (lines.Count < 2 || !lines.All(Ledger.IsValidLine))
            return AppError.Validation(AccountingErrors.LinesInvalid, "Each line is a debit or a credit on an account.");
        return await CheckAccountsAsync(lines.Select(l => l.AccountId), cancellationToken);
    }

    private async Task<AppError?> CheckAccountsAsync(IEnumerable<Guid> accountIds, CancellationToken cancellationToken)
    {
        var ids = accountIds.Distinct().ToList();
        var usable = await db.LedgerAccounts.CountAsync(a => ids.Contains(a.Id) && a.IsPostable && a.IsActive, cancellationToken);
        return usable == ids.Count ? null : AppError.Validation(AccountingErrors.AccountNotPostable, "Book only to active accounts that take entries (not headers).");
    }

    // ---- Reading --------------------------------------------------------------------------------------------------

    /// <summary>One page of entries (drafts and posted), filtered by dates, account, status and text.</summary>
    public async Task<EntryPage> ListEntriesAsync(EntryListQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var entries = db.JournalEntries.AsNoTracking();
        if (query.From is { } from)
        {
            var fromUtc = Ledger.ToUtc(from);
            entries = entries.Where(e => e.Date >= fromUtc);
        }
        if (query.To is { } to)
        {
            var toUtc = Ledger.ToUtc(to);
            entries = entries.Where(e => e.Date <= toUtc);
        }
        if (query.Status is { } status)
            entries = entries.Where(e => e.Status == status);
        if (query.AccountId is { } accountId)
            entries = entries.Where(e => db.JournalLines.Any(l => l.EntryId == e.Id && l.AccountId == accountId));
        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            if (long.TryParse(search, out var number))
            {
                entries = entries.Where(e => e.Number == number);
            }
            else
            {
                var term = search.ToLowerInvariant();
                // ToLower() runs in SQL (lower()), not in .NET.
#pragma warning disable CA1304, CA1311, CA1862
                entries = entries.Where(e => e.Description.ToLower().Contains(term) || (e.SourceKey != null && e.SourceKey.ToLower().Contains(term)));
#pragma warning restore CA1304, CA1311, CA1862
            }
        }
        var page = Math.Max(1, query.Page);
        var total = await entries.CountAsync(cancellationToken);
        var rows = await entries
            .OrderBy(e => e.Status == JournalEntryStatus.Draft ? 0 : 1).ThenByDescending(e => e.Date).ThenByDescending(e => e.Number)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(e => new { e.Id, e.Number, e.Date, e.Description, e.Status, e.SourceKey, e.ReversedById, e.ReversesId })
            .ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();
        var totals = (await db.JournalLines.AsNoTracking().Where(l => ids.Contains(l.EntryId)).Select(l => new { l.EntryId, l.Debit }).ToListAsync(cancellationToken))
            .GroupBy(l => l.EntryId).ToDictionary(g => g.Key, g => g.Sum(l => l.Debit));
        var items = rows.Select(r => new EntrySummary(
            r.Id, r.Number, Ledger.ToDate(r.Date), r.Description, r.Status, totals.GetValueOrDefault(r.Id), r.SourceKey is not null,
            r.ReversedById is not null, r.ReversesId is not null)).ToList();
        return new EntryPage(items, total, page, PageSize);
    }

    /// <summary>An entry with its lines and the entry it reverses or that reversed it; null when unknown.</summary>
    public async Task<EntryView?> GetEntryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entry = await db.JournalEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (entry is null)
            return null;
        var lines = await db.JournalLines.AsNoTracking().Where(l => l.EntryId == id).OrderBy(l => l.LineNumber)
            .Join(db.LedgerAccounts.IgnoreQueryFilters(), l => l.AccountId, a => a.Id,
                (l, a) => new EntryLineView(l.AccountId, a.Code, a.Name, l.Debit, l.Credit, l.Memo, l.Currency, l.CurrencyAmount))
            .ToListAsync(cancellationToken);
        var linked = new[] { entry.ReversesId, entry.ReversedById }.OfType<Guid>().ToList();
        var numbers = await db.JournalEntries.AsNoTracking().Where(e => linked.Contains(e.Id)).Select(e => new { e.Id, e.Number })
            .ToDictionaryAsync(e => e.Id, e => e.Number, cancellationToken);
        var posted = entry.Status == JournalEntryStatus.Posted;
        return new EntryView(
            entry.Id, entry.Number, Ledger.ToDate(entry.Date), entry.Description, entry.Status, entry.SourceKey, entry.SourceKey is not null,
            entry.ReversesId, entry.ReversesId is { } r ? numbers.GetValueOrDefault(r) : null,
            entry.ReversedById, entry.ReversedById is { } b ? numbers.GetValueOrDefault(b) : null,
            entry.PostedUtc, lines.Sum(l => l.Debit), lines,
            CanEdit: !posted, CanReverse: posted && entry.ReversedById is null && entry.ReversesId is null);
    }

    /// <summary>Every postable account with posted lines up to the date: debits, credits and the balance on its side.</summary>
    public async Task<TrialBalance> TrialBalanceAsync(DateOnly? asOf = null, CancellationToken cancellationToken = default)
    {
        var date = asOf ?? Today;
        var sums = await SumsAsync(date, cancellationToken);
        var accounts = await db.LedgerAccounts.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(a => a.Id, cancellationToken);
        var rows = sums.Where(s => s.Debit != 0 || s.Credit != 0)
            .Select(s => (Sum: s, Account: accounts[s.AccountId]))
            .OrderBy(x => x.Account.Code, StringComparer.Ordinal)
            .Select(x => new TrialBalanceRow(x.Account.Id, x.Account.Code, x.Account.Name, x.Account.Type, x.Sum.Debit, x.Sum.Credit,
                Math.Max(0, x.Sum.Debit - x.Sum.Credit), Math.Max(0, x.Sum.Credit - x.Sum.Debit)))
            .ToList();
        return new TrialBalance(date, store.Value.Currency, rows, rows.Sum(r => r.DebitBalance), rows.Sum(r => r.CreditBalance));
    }

    private async Task<List<AccountSum>> SumsAsync(DateOnly? asOf, CancellationToken cancellationToken)
    {
        var posted = db.JournalEntries.Where(e => e.Status == JournalEntryStatus.Posted);
        if (asOf is { } date)
        {
            var until = Ledger.ToUtc(date);
            posted = posted.Where(e => e.Date <= until);
        }
        var lines = await db.JournalLines.AsNoTracking().Where(l => posted.Any(e => e.Id == l.EntryId))
            .Select(l => new { l.AccountId, l.Debit, l.Credit }).ToListAsync(cancellationToken);
        return lines.GroupBy(l => l.AccountId).Select(g => new AccountSum(g.Key, g.Sum(l => l.Debit), g.Sum(l => l.Credit))).ToList();
    }

    // ---- Settings -------------------------------------------------------------------------------------------------

    /// <summary>The lock date, the base currency and the start of automatic entries (defaults before the first save).</summary>
    public async Task<AccountingSettingsView> SettingsAsync(CancellationToken cancellationToken = default)
    {
        var settings = await db.AccountingSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return new AccountingSettingsView(
            settings?.LockedUntil is { } locked ? Ledger.ToDate(locked) : null, store.Value.Currency,
            settings?.AutomaticFrom is { } from ? Ledger.ToDate(from) : null);
    }

    /// <summary>Closes the books up to a date (nothing may be posted on or before it); null opens them again.</summary>
    public async Task<AccountingSettingsView> SaveSettingsAsync(SaveAccountingSettingsRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = await db.AccountingSettings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = new AccountingSettings();
            db.AccountingSettings.Add(settings);
        }
        settings.LockedUntil = request.LockedUntil is { } date ? Ledger.ToUtc(date) : null;
        if (request.AutomaticFrom is { } from)
            settings.AutomaticFrom = Ledger.ToUtc(from);
        await db.SaveChangesAsync(cancellationToken);
        return await SettingsAsync(cancellationToken);
    }

    private async Task<DateOnly?> LockedUntilAsync(CancellationToken cancellationToken)
    {
        var locked = await db.AccountingSettings.AsNoTracking().Select(s => s.LockedUntil).FirstOrDefaultAsync(cancellationToken);
        return locked is { } value ? Ledger.ToDate(value) : null;
    }
}
