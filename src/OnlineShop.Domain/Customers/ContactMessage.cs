using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Customers;

/// <summary>Where a contact message stands in the staff inbox (staff set it; an answer marks it answered).</summary>
public enum ContactStatus
{
    New,

    Answered,

    Closed,
}

/// <summary>
/// A message from the contact form. Staff answer by email from the panel (<see cref="ContactReply"/>). Personal data:
/// exported and erased with the sender's account (by <see cref="CustomerId"/> or the same email).
/// </summary>
public sealed class ContactMessage : BaseEntity
{
    public const int NameMaxLength = 200;
    public const int SubjectMaxLength = 200;
    public const int BodyMaxLength = 4000;

    /// <summary>Shop-wide running number for staff ("#12"), from 1.</summary>
    public long Number { get; set; }

    public required string Name { get; set; }

    public required string Email { get; set; }

    public string? PhoneNumber { get; set; }

    public required string Subject { get; set; }

    public required string Body { get; set; }

    /// <summary>The page language, for the answer email.</summary>
    public string Locale { get; set; } = string.Empty;

    /// <summary>The signed-in customer who wrote it, if any.</summary>
    public string? CustomerId { get; set; }

    public ContactStatus Status { get; set; }

    public List<ContactReply> Replies { get; set; } = [];
}

/// <summary>An answer staff sent to a contact message (by email), never changed afterwards.</summary>
public sealed class ContactReply : BaseEntity
{
    public Guid MessageId { get; set; }

    public required string Body { get; set; }

    public string? StaffUserId { get; set; }
}
