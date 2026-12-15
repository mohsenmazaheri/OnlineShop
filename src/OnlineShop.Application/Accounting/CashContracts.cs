using FluentValidation;
using OnlineShop.Domain.Accounting;

namespace OnlineShop.Application.Accounting;

/// <summary>
/// A receipt, payment, expense or transfer, in the base currency.
/// </summary>
/// <param name="MoneyAccountId">The cash, bank or gateway account the money leaves (enters, for a receipt).</param>
/// <param name="CounterAccountId">The expense, the account paid or received for, or the money account a transfer goes to.</param>
/// <param name="Fee">Transfers only: what the receiving account does not get (booked as a payment fee).</param>
public sealed record SaveCashRequest(
    CashKind Kind, DateOnly Date, Guid MoneyAccountId, Guid CounterAccountId, decimal Amount, string Description,
    decimal Fee = 0, string? Party = null, string? Reference = null);

/// <summary>A booked cash transaction (the number is its journal entry's); <see cref="Voided"/>: that entry was reversed.</summary>
public sealed record CashSummary(
    Guid Id, CashKind Kind, DateOnly Date, Guid MoneyAccountId, string MoneyAccountCode, string MoneyAccountName,
    Guid CounterAccountId, string CounterAccountCode, string CounterAccountName, decimal Amount, decimal Fee,
    string? Party, string? Reference, string Description, Guid EntryId, long? Number, bool Voided);

public sealed record CashPage(IReadOnlyList<CashSummary> Items, int Total, int Page, int PageSize);

/// <summary>Filters: dates, kind, an account on either side, a text (party, reference, description) or entry number.</summary>
public sealed record CashListQuery(DateOnly? From, DateOnly? To, CashKind? Kind, Guid? AccountId, string? Search, int Page = 1);

/// <summary>What was booked: the transaction and its entry's number.</summary>
public sealed record CashBooked(Guid Id, Guid EntryId, long Number);

public sealed class SaveCashRequestValidator : AbstractValidator<SaveCashRequest>
{
    public SaveCashRequestValidator()
    {
        RuleFor(r => r.Kind).IsInEnum();
        RuleFor(r => r.MoneyAccountId).NotEmpty().WithErrorCode(AccountingErrors.MoneyAccountInvalid);
        RuleFor(r => r.CounterAccountId).NotEmpty().WithErrorCode(AccountingErrors.CounterAccountInvalid)
            .NotEqual(r => r.MoneyAccountId).WithErrorCode(AccountingErrors.CounterAccountInvalid);
        RuleFor(r => r.Amount).Must(a => CashRules.IsAmount(a) && a > 0).WithErrorCode(AccountingErrors.AmountInvalid);
        RuleFor(r => r.Fee).Must((r, fee) => CashRules.IsFeeValid(r.Kind, r.Amount, fee)).WithErrorCode(AccountingErrors.FeeInvalid);
        RuleFor(r => r.Description).NotEmpty().WithErrorCode(AccountingErrors.DescriptionRequired).MaximumLength(500).WithErrorCode(AccountingErrors.TextTooLong);
        RuleFor(r => r.Party!).MaximumLength(200).WithErrorCode(AccountingErrors.TextTooLong).When(r => r.Party is not null);
        RuleFor(r => r.Reference!).MaximumLength(100).WithErrorCode(AccountingErrors.TextTooLong).When(r => r.Reference is not null);
    }
}

/// <summary>How each kind of cash transaction is booked (pure).</summary>
public static class CashRules
{
    /// <summary>The entry's source type for cash transactions.</summary>
    public const string SourceType = "cash";

    private const int MemoLength = 300;

    /// <summary>A base-currency amount: not negative, at most two decimals.</summary>
    public static bool IsAmount(decimal amount) => amount >= 0 && Math.Round(amount, Ledger.Decimals) == amount;

    /// <summary>Only a transfer has a fee, below the amount moved.</summary>
    public static bool IsFeeValid(CashKind kind, decimal amount, decimal fee) =>
        IsAmount(fee) && (fee == 0 || (kind == CashKind.Transfer && fee < amount));

    /// <summary>
    /// The other side a kind takes: an expense account for an expense, another money account for a transfer, and for
    /// a receipt or payment any account that is not a money account (that is a transfer).
    /// </summary>
    public static bool IsCounterAllowed(CashKind kind, AccountType counterType, bool counterIsMoney) => kind switch
    {
        CashKind.Expense => counterType == AccountType.Expense,
        CashKind.Transfer => counterIsMoney,
        _ => !counterIsMoney,
    };

    /// <summary>
    /// The entry's lines: an expense or payment debits the other side and credits the money account; a receipt the
    /// opposite; a transfer credits the sending account with the whole amount, debits the receiving one with what
    /// arrived and the fee account with the fee.
    /// </summary>
    public static IReadOnlyList<JournalLineInput> Lines(SaveCashRequest request, Guid? feeAccountId)
    {
        ArgumentNullException.ThrowIfNull(request);
        var memo = Memo(request.Party, request.Reference);
        var amount = request.Amount;
        return request.Kind switch
        {
            CashKind.Receipt =>
            [
                new(request.MoneyAccountId, amount, 0, memo),
                new(request.CounterAccountId, 0, amount, memo),
            ],
            CashKind.Transfer when request.Fee > 0 =>
            [
                new(request.CounterAccountId, amount - request.Fee, 0, memo),
                new(feeAccountId ?? throw new ArgumentNullException(nameof(feeAccountId)), request.Fee, 0, memo),
                new(request.MoneyAccountId, 0, amount, memo),
            ],
            _ =>
            [
                new(request.CounterAccountId, amount, 0, memo),
                new(request.MoneyAccountId, 0, amount, memo),
            ],
        };
    }

    /// <summary>"Party · reference", as the lines' memo (null when neither is given).</summary>
    public static string? Memo(string? party, string? reference)
    {
        var parts = new[] { party?.Trim(), reference?.Trim() }.Where(p => !string.IsNullOrEmpty(p)).ToList();
        if (parts.Count == 0)
            return null;
        var memo = string.Join(" · ", parts);
        return memo.Length <= MemoLength ? memo : memo[..MemoLength];
    }
}
