using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;

namespace OnlineShop.Application.Assistant;

/// <summary>Deletes conversations with the assistant for good some weeks after their last word, also while the assistant is turned off.</summary>
public sealed class AssistantMaintenanceService(IApplicationDbContext db, TimeProvider clock)
{
    /// <summary>How long a conversation is kept (the privacy texts name it).</summary>
    public const int KeepDays = 30;

    private const int Batch = 500;

    /// <returns>How many conversations were deleted.</returns>
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var before = clock.GetUtcNow().UtcDateTime.AddDays(-KeepDays);
        var ids = await db.AssistantConversations.IgnoreQueryFilters().AsNoTracking().Where(c => c.LastMessageUtc < before).OrderBy(c => c.LastMessageUtc)
            .Take(Batch).Select(c => c.Id).ToListAsync(cancellationToken);
        await EraseAsync(db, ids, cancellationToken);
        return ids.Count;
    }

    /// <summary>Deletes these conversations with every word in them; the daily counts hold no personal data and stay.</summary>
    public static async Task EraseAsync(IApplicationDbContext db, IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
            return;
        await db.AssistantMessages.IgnoreQueryFilters().Where(m => ids.Contains(m.ConversationId)).ExecuteDeleteAsync(cancellationToken);
        await db.AssistantConversations.IgnoreQueryFilters().Where(c => ids.Contains(c.Id)).ExecuteDeleteAsync(cancellationToken);
    }
}
