using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Audit;

/// <summary>What happened to the audited row (a soft delete counts as <see cref="Deleted"/>).</summary>
public enum AuditAction
{
    Created,
    Updated,
    Deleted,
}

/// <summary>
/// Append-only record of one change a staff member made in the back office: who, when, through which request, to
/// which item, and each changed value before and after (personal data and secrets only as "changed").
/// </summary>
public sealed class AuditEntry : BaseEntity
{
    public required string ActorUserId { get; set; }

    public AuditAction Action { get; set; }

    /// <summary>The kind of item ("Product"); changes to its translations count as changes to it.</summary>
    public required string EntityType { get; set; }

    public required string EntityId { get; set; }

    /// <summary>A name, code or number that says which item it was (never personal data).</summary>
    public string? Label { get; set; }

    /// <summary>The request that made the change ("PUT /api/v1/admin/products/…").</summary>
    public string? Request { get; set; }

    /// <summary>JSON object: property → [before, after]; null values are absent ones.</summary>
    public string Changes { get; set; } = "{}";
}
