using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Accounting;

/// <summary>What an account is: its side of the balance sheet or of profit and loss.</summary>
public enum AccountType
{
    Asset,
    Liability,
    Equity,
    Income,
    Expense,
}

/// <summary>
/// An account of the chart of accounts. Accounts form a tree (group → account → sub-account, as deep as the shop
/// wants); only <see cref="IsPostable"/> accounts take journal lines, the others add up their children. Amounts are
/// always in the shop's base currency.
/// </summary>
public class LedgerAccount : BaseEntity
{
    /// <summary>The account's number ("1110"): digits, unique, sorts the chart.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public AccountType Type { get; set; }

    public Guid? ParentId { get; set; }

    /// <summary>Takes journal lines (a header only adds up its children).</summary>
    public bool IsPostable { get; set; } = true;

    /// <summary>No new lines (its history stays).</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>What the shop's automatic entries use it for ("sales", "tax_payable"); at most one account each.</summary>
    public string? SystemRole { get; set; }

    /// <summary>Income and expense accounts that reduce their side (sales discounts and returns) have a debit balance.</summary>
    public bool IsContra { get; set; }

    /// <summary>A cash, bank or payment-gateway account: money is received into it, paid from it and moved between such accounts.</summary>
    public bool IsMoney { get; set; }
}

/// <summary>Where a journal entry stands: only posted entries count in the books and the reports.</summary>
public enum JournalEntryStatus
{
    /// <summary>Written by staff, not yet in the books: may still change or be deleted.</summary>
    Draft,

    /// <summary>In the books: never changes; a mistake is undone by a reversing entry.</summary>
    Posted,
}

/// <summary>
/// A journal entry (document): balanced lines (debits = credits) on one date. Once posted it gets the next number of
/// one unbroken sequence and never changes; it is corrected only by a reversing entry, which points back to it.
/// Automatic entries (sales, payments …) carry the <see cref="SourceKey"/> of what caused them, at most once.
/// </summary>
public class JournalEntry : BaseEntity
{
    /// <summary>The document number, given when posted (1, 2, 3 …).</summary>
    public long? Number { get; set; }

    /// <summary>The accounting date (UTC midnight of the day it counts for).</summary>
    public DateTime Date { get; set; }

    public string Description { get; set; } = string.Empty;

    public JournalEntryStatus Status { get; set; } = JournalEntryStatus.Draft;

    /// <summary>What caused an automatic entry ("order:1001:paid"): unique, so it is never booked twice. Null for staff's entries.</summary>
    public string? SourceKey { get; set; }

    /// <summary>What kind of source an automatic entry comes from ("sale", "refund", "stock" …).</summary>
    public string? SourceType { get; set; }

    /// <summary>The id of that source (the order, refund, stock movement …): finds what is not booked yet.</summary>
    public Guid? SourceId { get; set; }

    /// <summary>The entry this one reverses.</summary>
    public Guid? ReversesId { get; set; }

    /// <summary>The entry that reversed this one.</summary>
    public Guid? ReversedById { get; set; }

    public DateTime? PostedUtc { get; set; }

    /// <summary>Who wrote it (null: the shop itself).</summary>
    public string? ActorUserId { get; set; }

    public ICollection<JournalLine> Lines { get; set; } = new List<JournalLine>();
}

/// <summary>
/// One line of an entry: a debit or a credit on one account, in the base currency. An amount that came in another
/// currency keeps it (<see cref="Currency"/>, <see cref="CurrencyAmount"/>, <see cref="ExchangeRate"/>).
/// </summary>
public class JournalLine : BaseEntity
{
    public Guid EntryId { get; set; }

    public Guid AccountId { get; set; }

    public int LineNumber { get; set; }

    public decimal Debit { get; set; }

    public decimal Credit { get; set; }

    public string? Memo { get; set; }

    public string? Currency { get; set; }

    public decimal? CurrencyAmount { get; set; }

    /// <summary>Units of <see cref="Currency"/> per base unit.</summary>
    public decimal? ExchangeRate { get; set; }
}

/// <summary>
/// The books' settings: nothing may be posted on or before <see cref="LockedUntil"/> (a closed period); the shop books
/// its own entries for what happened from <see cref="AutomaticFrom"/> on (what came before is the opening balance).
/// </summary>
public class AccountingSettings : BaseEntity
{
    public DateTime? LockedUntil { get; set; }

    public DateTime? AutomaticFrom { get; set; }

    /// <summary>The stock held before <see cref="AutomaticFrom"/> was booked as the opening inventory.</summary>
    public bool OpeningBooked { get; set; }
}
