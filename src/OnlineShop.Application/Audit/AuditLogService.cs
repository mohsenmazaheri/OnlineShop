using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Application.Staff;
using OnlineShop.Domain.Audit;

namespace OnlineShop.Application.Audit;

/// <summary>One changed value; "•••" stands for personal data or a secret that changed.</summary>
public sealed record AuditChange(string Property, string? Before, string? After);

public sealed record AuditEntryView(
    Guid Id,
    DateTime Utc,
    string ActorUserId,
    string? ActorName,
    AuditAction Action,
    string EntityType,
    string EntityId,
    string? Label,
    string? Request,
    IReadOnlyList<AuditChange> Changes);

/// <summary>A page of the log, newest first, with the kinds of items and the staff that appear in it (for the filters).</summary>
public sealed record AuditPage(
    IReadOnlyList<AuditEntryView> Items,
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<string> EntityTypes,
    IReadOnlyList<AuditActorView> Actors);

public sealed record AuditActorView(string UserId, string? Name);

/// <param name="From">First day (UTC), inclusive.</param>
/// <param name="To">Last day (UTC), inclusive.</param>
/// <param name="Search">Text in the item's id, label or request.</param>
public sealed record AuditQuery(DateOnly? From = null, DateOnly? To = null, string? ActorUserId = null, string? EntityType = null,
    AuditAction? Action = null, string? Search = null, int Page = 1);

/// <summary>Reads the back-office audit log (written by the persistence layer on every staff change).</summary>
public sealed class AuditLogService(IApplicationDbContext db, IStaffIdentity staff)
{
    public const int PageSize = 50;

    /// <summary>One page of the audit log, newest first, filtered by days, staff member, item type, action and text.</summary>
    public async Task<AuditPage> ListAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var entries = db.AuditEntries.AsNoTracking();
        if (query.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            entries = entries.Where(e => e.CreatedUtc >= start);
        }
        if (query.To is { } to)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            entries = entries.Where(e => e.CreatedUtc < end);
        }
        if (!string.IsNullOrWhiteSpace(query.ActorUserId)) entries = entries.Where(e => e.ActorUserId == query.ActorUserId);
        if (!string.IsNullOrWhiteSpace(query.EntityType)) entries = entries.Where(e => e.EntityType == query.EntityType);
        if (query.Action is { } action) entries = entries.Where(e => e.Action == action);
        if (query.Search?.Trim() is { Length: > 0 } text)
        {
            var search = text.Length > 100 ? text[..100] : text;
            entries = entries.Where(e => e.EntityId.Contains(search) || (e.Label != null && e.Label.Contains(search)) || (e.Request != null && e.Request.Contains(search)));
        }

        var page = Math.Max(1, query.Page);
        var total = await entries.CountAsync(cancellationToken);
        var rows = await entries.OrderByDescending(e => e.CreatedUtc).ThenByDescending(e => e.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
        var types = await db.AuditEntries.AsNoTracking().Select(e => e.EntityType).Distinct().OrderBy(t => t).ToListAsync(cancellationToken);
        var actorIds = await db.AuditEntries.AsNoTracking().Select(e => e.ActorUserId).Distinct().ToListAsync(cancellationToken);

        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var id in actorIds)
            names[id] = (await staff.FindAsync(id))?.Name;

        var items = rows.Select(e => new AuditEntryView(e.Id, e.CreatedUtc, e.ActorUserId, names.GetValueOrDefault(e.ActorUserId), e.Action,
            e.EntityType, e.EntityId, e.Label, e.Request, Changes(e.Changes))).ToList();
        var actors = actorIds.Select(id => new AuditActorView(id, names.GetValueOrDefault(id))).OrderBy(a => a.Name ?? a.UserId, StringComparer.CurrentCulture).ToList();
        return new AuditPage(items, total, page, PageSize, types, actors);
    }

    /// <summary>The stored JSON (property → [before, after]) as a list; anything unreadable gives no changes.</summary>
    public static IReadOnlyList<AuditChange> Changes(string json)
    {
        try
        {
            var map = JsonSerializer.Deserialize<Dictionary<string, string?[]>>(json);
            return map is null
                ? []
                : map.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .Select(p => new AuditChange(p.Key, p.Value.ElementAtOrDefault(0), p.Value.ElementAtOrDefault(1)))
                    .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
