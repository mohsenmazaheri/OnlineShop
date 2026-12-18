using FluentValidation;
using OnlineShop.Domain.Accounting;

namespace OnlineShop.Application.Accounting;

/// <summary>Stable error codes of the books (translated by the web app under admin.accountingErrors).</summary>
public static class AccountingErrors
{
    public const string AccountNotFound = "accounting.account_not_found";
    public const string CodeInvalid = "accounting.code_invalid";
    public const string CodeExists = "accounting.code_exists";
    public const string NameRequired = "accounting.name_required";
    public const string ParentInvalid = "accounting.parent_invalid";
    public const string AccountUsed = "accounting.account_used";
    public const string AccountSystem = "accounting.account_system";
    public const string AccountNotPostable = "accounting.account_not_postable";
    public const string EntryNotFound = "accounting.entry_not_found";
    public const string LinesInvalid = "accounting.lines_invalid";
    public const string Unbalanced = "accounting.unbalanced";
    public const string DateLocked = "accounting.date_locked";
    public const string NotDraft = "accounting.not_draft";
    public const string AlreadyReversed = "accounting.already_reversed";
    public const string DescriptionRequired = "accounting.description_required";
    public const string TextTooLong = "accounting.text_too_long";
    public const string MoneyFlagInvalid = "accounting.money_flag_invalid";
    public const string MoneyAccountInvalid = "accounting.money_account_invalid";
    public const string CounterAccountInvalid = "accounting.counter_account_invalid";
    public const string AmountInvalid = "accounting.amount_invalid";
    public const string FeeInvalid = "accounting.fee_invalid";
    public const string PeriodInvalid = "accounting.period_invalid";
    public const string ReportUnknown = "accounting.report_unknown";
}

/// <summary>An account with what was posted to it up to the asked date (a header: its children's sums).</summary>
/// <param name="Balance">Debits − credits on debit-side accounts (assets, expenses, contra income), credits − debits on the others.</param>
public sealed record AccountView(
    Guid Id, string Code, string Name, AccountType Type, Guid? ParentId, bool IsPostable, bool IsActive, bool IsContra, string? SystemRole, int Depth,
    decimal Debit, decimal Credit, decimal Balance, bool IsMoney = false);

/// <param name="IsMoney">A cash, bank or gateway account (only a postable asset account).</param>
public sealed record SaveAccountRequest(string Code, string Name, AccountType Type, Guid? ParentId, bool IsPostable, bool IsActive, bool IsContra, bool IsMoney = false);

public sealed record JournalLineInput(Guid AccountId, decimal Debit, decimal Credit, string? Memo);

/// <summary>A draft entry by staff: lines need not balance yet (posting checks).</summary>
public sealed record SaveEntryRequest(DateOnly Date, string Description, IReadOnlyList<JournalLineInput> Lines);

public sealed record ReverseEntryRequest(DateOnly? Date, string? Reason);

public sealed record EntryLineView(Guid AccountId, string AccountCode, string AccountName, decimal Debit, decimal Credit, string? Memo, string? Currency, decimal? CurrencyAmount);

/// <summary>An entry with its lines; <see cref="Automatic"/>: booked by the shop itself from <see cref="SourceKey"/>.</summary>
public sealed record EntryView(
    Guid Id, long? Number, DateOnly Date, string Description, JournalEntryStatus Status, string? SourceKey, bool Automatic,
    Guid? ReversesId, long? ReversesNumber, Guid? ReversedById, long? ReversedByNumber, DateTime? PostedUtc, decimal Total, IReadOnlyList<EntryLineView> Lines,
    bool CanEdit, bool CanReverse);

public sealed record EntrySummary(Guid Id, long? Number, DateOnly Date, string Description, JournalEntryStatus Status, decimal Total, bool Automatic, bool Reversed, bool IsReversal);

public sealed record EntryPage(IReadOnlyList<EntrySummary> Items, int Total, int Page, int PageSize);

/// <summary>The journal's filters: dates, an account, a search over the description and number, the status.</summary>
public sealed record EntryListQuery(DateOnly? From, DateOnly? To, Guid? AccountId, string? Search, JournalEntryStatus? Status, int Page = 1);

/// <summary>A trial balance row: the postable account's posted debits and credits up to the date.</summary>
public sealed record TrialBalanceRow(Guid AccountId, string Code, string Name, AccountType Type, decimal Debit, decimal Credit, decimal DebitBalance, decimal CreditBalance);

public sealed record TrialBalance(DateOnly AsOf, string Currency, IReadOnlyList<TrialBalanceRow> Rows, decimal TotalDebit, decimal TotalCredit);

/// <param name="AutomaticFrom">The shop books its own entries for what happened from this day on.</param>
public sealed record AccountingSettingsView(DateOnly? LockedUntil, string Currency, DateOnly? AutomaticFrom = null);

/// <param name="AutomaticFrom">Null keeps the current day.</param>
public sealed record SaveAccountingSettingsRequest(DateOnly? LockedUntil, DateOnly? AutomaticFrom = null);

/// <summary>
/// An entry the shop books itself (sales, payments …): posted at once, at most once per <see cref="SourceKey"/>;
/// <see cref="SourceType"/> and <see cref="SourceId"/> name what it books.
/// </summary>
public sealed record AutomaticEntry(
    string SourceKey, DateOnly Date, string Description, IReadOnlyList<AutomaticLine> Lines, string? SourceType = null, Guid? SourceId = null);

/// <summary>Staff's entry for something recorded elsewhere (<see cref="SourceType"/> + <see cref="SourceId"/>), posted at once.</summary>
public sealed record SourceEntry(DateOnly Date, string Description, IReadOnlyList<JournalLineInput> Lines, string SourceType, Guid SourceId);

public sealed record PostedEntry(Guid Id, long Number);

/// <summary>A line of an automatic entry, on the account that holds <see cref="Role"/>; currency details are kept for amounts that came in another one.</summary>
public sealed record AutomaticLine(string Role, decimal Debit, decimal Credit, string? Memo = null, string? Currency = null, decimal? CurrencyAmount = null, decimal? ExchangeRate = null);

public sealed class SaveAccountRequestValidator : AbstractValidator<SaveAccountRequest>
{
    public SaveAccountRequestValidator()
    {
        RuleFor(r => r.Code).Matches("^[0-9]{1,20}$").WithErrorCode(AccountingErrors.CodeInvalid);
        RuleFor(r => r.Name).NotEmpty().WithErrorCode(AccountingErrors.NameRequired).MaximumLength(200).WithErrorCode(AccountingErrors.TextTooLong);
        RuleFor(r => r.Type).IsInEnum();
        RuleFor(r => r.IsMoney).Must((r, money) => !money || (r.Type == AccountType.Asset && r.IsPostable)).WithErrorCode(AccountingErrors.MoneyFlagInvalid);
    }
}

public sealed class SaveEntryRequestValidator : AbstractValidator<SaveEntryRequest>
{
    public SaveEntryRequestValidator()
    {
        RuleFor(r => r.Description).NotEmpty().WithErrorCode(AccountingErrors.DescriptionRequired).MaximumLength(500).WithErrorCode(AccountingErrors.TextTooLong);
        RuleFor(r => r.Lines).NotNull().Must(l => l is null || l.Count is >= 2 and <= 200).WithErrorCode(AccountingErrors.LinesInvalid);
        RuleForEach(r => r.Lines).Must(Ledger.IsValidLine).WithErrorCode(AccountingErrors.LinesInvalid);
        RuleForEach(r => r.Lines).Must(l => l.Memo is null || l.Memo.Length <= 300).WithErrorCode(AccountingErrors.TextTooLong);
    }
}

public sealed class ReverseEntryRequestValidator : AbstractValidator<ReverseEntryRequest>
{
    public ReverseEntryRequestValidator() =>
        RuleFor(r => r.Reason!).MaximumLength(300).WithErrorCode(AccountingErrors.TextTooLong).When(r => r.Reason is not null);
}

/// <summary>The rules of double entry, without data access.</summary>
public static class Ledger
{
    /// <summary>Base-currency amounts carry at most two decimals.</summary>
    public const int Decimals = 2;

    /// <summary>A line is a debit or a credit: one side positive, the other zero, with at most two decimals.</summary>
    public static bool IsValidLine(JournalLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return IsValidAmounts(line.Debit, line.Credit) && line.AccountId != Guid.Empty;
    }

    public static bool IsValidAmounts(decimal debit, decimal credit) =>
        debit >= 0 && credit >= 0 && (debit > 0) != (credit > 0)
        && Math.Round(debit, Decimals) == debit && Math.Round(credit, Decimals) == credit;

    /// <summary>Debits equal credits (and something is booked).</summary>
    public static bool IsBalanced(IEnumerable<(decimal Debit, decimal Credit)> lines)
    {
        var list = lines.ToList();
        var debit = list.Sum(l => l.Debit);
        return list.Count >= 2 && debit > 0 && debit == list.Sum(l => l.Credit);
    }

    /// <summary>Assets and expenses (and contra income such as discounts) grow with debits; the rest with credits.</summary>
    public static bool IsDebitSide(AccountType type, bool isContra) =>
        (type is AccountType.Asset or AccountType.Expense) != isContra;

    public static decimal Balance(AccountType type, bool isContra, decimal debit, decimal credit) =>
        IsDebitSide(type, isContra) ? debit - credit : credit - debit;

    /// <summary>The day an entry counts for, stored as UTC midnight.</summary>
    public static DateTime ToUtc(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public static DateOnly ToDate(DateTime utc) => DateOnly.FromDateTime(utc);
}
