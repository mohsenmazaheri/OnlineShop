using System.Collections;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using OnlineShop.Application.Audit;
using OnlineShop.Domain.Audit;

namespace OnlineShop.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Writes an <see cref="AuditEntry"/> for every item a staff member adds, changes or deletes in a back-office request,
/// in the same SaveChanges. Runs after <see cref="AuditableEntityInterceptor"/>, so soft deletes are seen as deletes.
/// Translations (owned types) count as changes to their owner. Bulk ExecuteUpdate/ExecuteDelete are not seen.
/// </summary>
public sealed class AuditLogInterceptor(IAuditActor actor, TimeProvider clock) : SaveChangesInterceptor
{
    public const int MaxValueLength = 200;
    public const string Hidden = "•••";

    /// <summary>Kinds never audited: the logs themselves, indexes and queues, keys, and accounts (staff changes have their own log).</summary>
    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
    {
        nameof(AuditEntry), "StaffAuditEntry", "SearchOutboxEntry", "SearchEngineOutboxEntry", "SearchDocument", "SearchTermStat",
        "DataProtectionKey", "AppUser", "PhoneVerificationCode",
        // Written by visitors; staff only read them.
        "AssistantConversation", "AssistantMessage", "AssistantDay",
    };

    /// <summary>Kinds holding personal data: which properties changed is kept, their values are not.</summary>
    private static readonly HashSet<string> Personal = new(StringComparer.Ordinal)
    {
        "Order", "OrderEvent", "CustomerAddress", "Payment", "ProductReview", "ReturnRequest", "Refund", "PushSubscription",
        "Cart", "CartItem", "WishlistItem", "CompareItem", "StaffInvitation", "WishlistAlert", "NewsletterSubscriber",
        "ContactMessage", "ContactReply",
    };

    private static readonly string[] SecretWords = ["Password", "Secret", "Token", "Hash", "Salt", "Stamp", "CardMask"];

    private static readonly string[] LabelProperties = ["Name", "Title", "Code", "SKU", "Sku", "Number", "PublicNumber", "Slug"];

    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal) { "Id", "CreatedUtc", "ModifiedUtc", "IsDeleted" };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Record(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Record(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private sealed class Pending(string type, string id)
    {
        public string Type { get; } = type;
        public string Id { get; } = id;
        public AuditAction? Action { get; set; }
        public string? Label { get; set; }
        public SortedDictionary<string, string?[]> Changes { get; } = new(StringComparer.Ordinal);
    }

    private void Record(DbContext? context)
    {
        if (context is null || actor.StaffUserId is not { } staffUserId)
            return;

        context.ChangeTracker.DetectChanges();
        var pending = new Dictionary<(string, string), Pending>();
        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;
            var ownership = entry.Metadata.FindOwnership();
            var root = ownership is null ? entry.Metadata : Root(ownership);
            var type = root.ClrType.Name;
            if (Skipped.Contains(type) || root.ClrType.Namespace?.StartsWith("Microsoft.", StringComparison.Ordinal) == true)
                continue;
            var personal = Personal.Contains(type);

            if (ownership is null)
            {
                var item = Get(pending, type, Key(entry));
                item.Action = ActionOf(entry);
                item.Label ??= personal ? Value(entry, "Number") : LabelOf(entry);
                if (item.Action != AuditAction.Deleted)
                    Collect(item, entry, "", personal);
            }
            else
            {
                var (ownerId, prefix) = OwnerPath(entry, ownership);
                var item = Get(pending, type, ownerId);
                Collect(item, entry, prefix, personal);
            }
        }

        // Only a translation changed: the owner itself is tracked unchanged, its name still says which item it is.
        foreach (var item in pending.Values.Where(i => i.Label is null && !Personal.Contains(i.Type)))
        {
            var owner = context.ChangeTracker.Entries()
                .FirstOrDefault(e => e.Metadata.FindOwnership() is null && e.Metadata.ClrType.Name == item.Type && Key(e) == item.Id);
            if (owner is not null) item.Label = LabelOf(owner);
        }

        // Added after the timestamp interceptor ran: stamp the time here.
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var item in pending.Values)
        {
            var action = item.Action ?? AuditAction.Updated;
            if (action == AuditAction.Deleted)
                item.Changes.Clear(); // its translations go with it
            if (action == AuditAction.Updated && item.Changes.Count == 0)
                continue;
            context.Add(new AuditEntry
            {
                CreatedUtc = now,
                ActorUserId = staffUserId,
                Action = action,
                EntityType = item.Type,
                EntityId = item.Id,
                Label = Truncate(item.Label),
                Request = actor.Request,
                Changes = JsonSerializer.Serialize(item.Changes),
            });
        }
    }

    private static Pending Get(Dictionary<(string, string), Pending> pending, string type, string id)
    {
        if (!pending.TryGetValue((type, id), out var item))
            pending[(type, id)] = item = new Pending(type, id);
        return item;
    }

    private static IReadOnlyEntityType Root(IForeignKey ownership)
    {
        IReadOnlyEntityType type = ownership.PrincipalEntityType;
        while (type.FindOwnership() is { } parent)
            type = parent.PrincipalEntityType;
        return type;
    }

    private static AuditAction ActionOf(EntityEntry entry) => entry.State switch
    {
        EntityState.Added => AuditAction.Created,
        EntityState.Deleted => AuditAction.Deleted,
        _ when entry.Metadata.FindProperty("IsDeleted") is not null && entry.Property("IsDeleted") is { IsModified: true, CurrentValue: true } => AuditAction.Deleted,
        _ => AuditAction.Updated,
    };

    /// <summary>Owner's id and "Translations[en]." for an owned row (the owner's key is left out of the bracket).</summary>
    private static (string OwnerId, string Prefix) OwnerPath(EntityEntry entry, IForeignKey ownership)
    {
        var ownerKey = ownership.Properties.Select(p => entry.Property(p.Name).CurrentValue).ToList();
        var ownerId = string.Join(':', ownerKey.Select(Text));
        var own = entry.Metadata.FindPrimaryKey()?.Properties.Where(p => !ownership.Properties.Contains(p))
            .Select(p => Text(entry.Property(p.Name).CurrentValue)).ToList() ?? [];
        var navigation = ownership.PrincipalToDependent?.Name ?? entry.Metadata.ClrType.Name;
        return (ownerId, own.Count == 0 ? $"{navigation}." : $"{navigation}[{string.Join(',', own)}].");
    }

    private static void Collect(Pending item, EntityEntry entry, string prefix, bool personal)
    {
        foreach (var property in entry.Properties)
        {
            var name = property.Metadata.Name;
            if (Ignored.Contains(name) || property.Metadata.IsShadowProperty() || property.Metadata.IsKey() && prefix.Length > 0)
                continue;
            string? before, after;
            switch (entry.State)
            {
                case EntityState.Added:
                    if (property.CurrentValue is null) continue;
                    (before, after) = (null, Text(property.CurrentValue));
                    break;
                case EntityState.Deleted:
                    if (property.OriginalValue is null) continue;
                    (before, after) = (Text(property.OriginalValue), null);
                    break;
                default:
                    if (!property.IsModified || Equals(property.OriginalValue, property.CurrentValue)) continue;
                    (before, after) = (Text(property.OriginalValue), Text(property.CurrentValue));
                    break;
            }
            var hidden = personal || SecretWords.Any(w => name.Contains(w, StringComparison.Ordinal));
            item.Changes[prefix + name] = hidden
                ? [before is null ? null : Hidden, after is null ? null : Hidden]
                : [Truncate(before), Truncate(after)];
        }
    }

    private static string Key(EntityEntry entry) =>
        string.Join(':', entry.Metadata.FindPrimaryKey()?.Properties.Select(p => Text(entry.Property(p.Name).CurrentValue)) ?? []);

    private static string? LabelOf(EntityEntry entry) =>
        LabelProperties.Select(name => Value(entry, name)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string? Value(EntityEntry entry, string name) =>
        entry.Metadata.FindProperty(name) is null ? null : Text(entry.Property(name).CurrentValue ?? entry.Property(name).OriginalValue);

    /// <summary>A value as invariant text: dates in ISO 8601, lists joined, bytes not shown.</summary>
    public static string? Text(object? value) => value switch
    {
        null => null,
        string s => s,
        DateTime d => d.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("O", CultureInfo.InvariantCulture),
        byte[] => "(binary)",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable list => string.Join(", ", list.Cast<object?>().Select(Text)),
        _ => value.ToString(),
    };

    private static string? Truncate(string? text) => text is { Length: > MaxValueLength } ? text[..MaxValueLength] + "…" : text;
}
