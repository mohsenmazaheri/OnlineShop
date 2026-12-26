using Microsoft.EntityFrameworkCore;
using OnlineShop.Application.Common;
using OnlineShop.Domain.Assistant;

namespace OnlineShop.Application.Assistant;

/// <summary>The only writer of the assistant's daily numbers: adds to them in the database, so two answers at once both count.</summary>
public static class AssistantDays
{
    public static async Task AddAsync(IApplicationDbContext db, DateOnly day, Action<AssistantDay> add, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(add);
        var by = new AssistantDay { Day = day };
        add(by);
        if (await PlusAsync(db, by, cancellationToken))
            return;
        db.AssistantDays.Add(by);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another question opened the day at the same moment.
            db.ChangeTracker.Clear();
            if (!await PlusAsync(db, by, cancellationToken))
                throw;
        }
    }

    private static async Task<bool> PlusAsync(IApplicationDbContext db, AssistantDay by, CancellationToken cancellationToken) =>
        await db.AssistantDays.Where(d => d.Day == by.Day).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Questions, d => d.Questions + by.Questions)
            .SetProperty(d => d.Answers, d => d.Answers + by.Answers)
            .SetProperty(d => d.Unanswered, d => d.Unanswered + by.Unanswered)
            .SetProperty(d => d.Failed, d => d.Failed + by.Failed)
            .SetProperty(d => d.Helpful, d => d.Helpful + by.Helpful)
            .SetProperty(d => d.NotHelpful, d => d.NotHelpful + by.NotHelpful)
            .SetProperty(d => d.InputTokens, d => d.InputTokens + by.InputTokens)
            .SetProperty(d => d.OutputTokens, d => d.OutputTokens + by.OutputTokens)
            .SetProperty(d => d.AnswerMilliseconds, d => d.AnswerMilliseconds + by.AnswerMilliseconds), cancellationToken) == 1;
}
