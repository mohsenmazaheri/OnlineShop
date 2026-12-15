namespace OnlineShop.Application.Audit;

/// <summary>
/// Who is changing things in the back office right now: a signed-in user in an admin request. Changes made by
/// customers, guests and background workers have no actor and are not audited.
/// </summary>
public interface IAuditActor
{
    string? StaffUserId { get; }

    /// <summary>The request's method and path, for the record.</summary>
    string? Request { get; }
}

/// <summary>Nobody: the default outside the web API.</summary>
public sealed class NoAuditActor : IAuditActor
{
    public string? StaffUserId => null;

    public string? Request => null;
}
