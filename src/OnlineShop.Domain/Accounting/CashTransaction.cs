using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Accounting;

/// <summary>What a cash or bank transaction does with the money account.</summary>
public enum CashKind
{
    /// <summary>Money paid for an expense (rent, wages, postage): debit the expense, credit the money account.</summary>
    Expense,

    /// <summary>Money received for something other than a sale (capital, a loan, other income): debit the money account.</summary>
    Receipt,

    /// <summary>Money paid to settle a debt or for anything that is not an expense (a supplier, tax, the owner): credit the money account.</summary>
    Payment,

    /// <summary>Money moved between two money accounts (a gateway's settlement to the bank, cash to the bank), less a fee.</summary>
    Transfer,
}

/// <summary>
/// A receipt, payment, expense or transfer of the shop's money, booked at once as one posted journal entry
/// (<see cref="EntryId"/>). It never changes; a mistake is undone by reversing that entry, which voids it.
/// Amounts are in the shop's base currency.
/// </summary>
public class CashTransaction : BaseEntity
{
    public CashKind Kind { get; set; }

    /// <summary>The accounting date (UTC midnight).</summary>
    public DateTime Date { get; set; }

    /// <summary>The cash, bank or gateway account the money leaves (expense, payment, transfer) or enters (receipt).</summary>
    public Guid MoneyAccountId { get; set; }

    /// <summary>The other side: the expense, the account paid or received for, or the money account a transfer goes to.</summary>
    public Guid CounterAccountId { get; set; }

    public decimal Amount { get; set; }

    /// <summary>What a transfer's receiving account does not get (a gateway's or bank's fee), booked as a payment fee.</summary>
    public decimal Fee { get; set; }

    /// <summary>Who was paid or paid the shop (a supplier, the landlord).</summary>
    public string? Party { get; set; }

    /// <summary>The bill's, receipt's or bank transfer's number.</summary>
    public string? Reference { get; set; }

    public string Description { get; set; } = string.Empty;

    /// <summary>The posted entry that books it.</summary>
    public Guid EntryId { get; set; }

    public string? ActorUserId { get; set; }
}
