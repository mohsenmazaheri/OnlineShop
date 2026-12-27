using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Common;
using OnlineShop.Application.Features;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Assistant;

namespace OnlineShop.Application.Assistant;

/// <summary>
/// The shop's side of the assistant: is the model ready, the last days in numbers, what customers asked (above all what
/// it could not answer: the list of facts to add), and the shop's own greeting and facts for it.
/// </summary>
public sealed class AssistantDeskService(
    IApplicationDbContext db, IAssistantAgent agent, IProductQueries products, IStoreFeatures features, StoreTime time, IOptions<StoreOptions> store)
{
    public const int ReportDays = 30;
    public const int PageSize = 30;

    public async Task<AssistantOverview> OverviewAsync(CancellationToken cancellationToken = default)
    {
        var from = time.Today.AddDays(1 - ReportDays);
        var days = await db.AssistantDays.AsNoTracking().Where(d => d.Day >= from).ToListAsync(cancellationToken);
        var answers = days.Sum(d => d.Answers);
        var available = features.IsOn(Feature.Assistant);
        return new AssistantOverview(
            available, agent.Model, available ? await agent.CheckAsync(cancellationToken) : AssistantHealth.Unreachable, ReportDays,
            days.Sum(d => d.Questions), answers, days.Sum(d => d.Unanswered), days.Sum(d => d.Failed), days.Sum(d => d.Helpful), days.Sum(d => d.NotHelpful),
            answers == 0 ? null : (int)Math.Ceiling(days.Sum(d => d.AnswerMilliseconds) / 1000d / answers), days.Sum(d => d.InputTokens), days.Sum(d => d.OutputTokens),
            await TextsAsync(cancellationToken));
    }

    /// <summary>What customers asked, the newest first.</summary>
    public async Task<AssistantQuestionPage> QuestionsAsync(AssistantFilter filter, int page, CancellationToken cancellationToken = default)
    {
        var questions = db.AssistantMessages.AsNoTracking().Where(q => q.FromCustomer);
        questions = filter switch
        {
            AssistantFilter.Unanswered => questions.Where(q => !db.AssistantMessages.Any(a => a.ConversationId == q.ConversationId && a.Number == q.Number + 1 && !a.Unanswered)),
            AssistantFilter.NotHelpful => questions.Where(q => db.AssistantMessages.Any(a => a.ConversationId == q.ConversationId && a.Number == q.Number + 1 && a.Helpful == false)),
            _ => questions,
        };
        page = Math.Max(1, page);
        var total = await questions.CountAsync(cancellationToken);
        var rows = await questions.OrderByDescending(q => q.CreatedUtc).ThenByDescending(q => q.Id).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.ConversationId).Distinct().ToList();
        var locales = await db.AssistantConversations.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Locale, cancellationToken);
        var answers = (await db.AssistantMessages.AsNoTracking().Where(a => ids.Contains(a.ConversationId) && !a.FromCustomer)
            .Select(a => new { a.ConversationId, a.Number, a.Unanswered, a.Helpful }).ToListAsync(cancellationToken)).ToDictionary(a => (a.ConversationId, a.Number));
        return new AssistantQuestionPage(rows.Select(q =>
        {
            var answer = answers.GetValueOrDefault((q.ConversationId, q.Number + 1));
            return new AssistantQuestionView(q.ConversationId, q.Body, locales.GetValueOrDefault(q.ConversationId, ""), q.CreatedUtc, answer is { Unanswered: false }, answer?.Helpful);
        }).ToList(), total, page, PageSize);
    }

    public async Task<Result<AssistantConversationView>> ConversationAsync(Guid id, string? locale, CancellationToken cancellationToken = default)
    {
        if (await db.AssistantConversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } conversation)
            return AppError.NotFound(AssistantErrors.NotFound, "No such conversation; they are kept for a few weeks only.");
        var messages = await db.AssistantMessages.AsNoTracking().Where(m => m.ConversationId == id).OrderBy(m => m.Number).ToListAsync(cancellationToken);
        return new AssistantConversationView(conversation.Id, conversation.CustomerId, conversation.Locale, conversation.CreatedUtc,
            await AssistantService.ViewsAsync(products, messages, store.Value.ContentLocale(locale), cancellationToken));
    }

    /// <summary>Saves the greeting and the facts of every language that is sent; empty texts are allowed.</summary>
    public async Task<Result<IReadOnlyList<AssistantTextView>>> SaveTextsAsync(SaveAssistantTextsRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var known = store.Value.LocaleList;
        var texts = (request.Texts ?? []).Where(t => t is not null && known.Contains(t.Locale, StringComparer.Ordinal)).DistinctBy(t => t.Locale).ToList();
        if (texts.Any(t => t.Greeting?.Trim().Length > AssistantText.GreetingMaxLength || t.Knowledge?.Trim().Length > AssistantText.KnowledgeMaxLength))
            return AppError.Validation(AssistantErrors.TextTooLong, $"At most {AssistantText.GreetingMaxLength} characters for the greeting and {AssistantText.KnowledgeMaxLength} for the facts.");
        var rows = await db.AssistantTexts.ToListAsync(cancellationToken);
        foreach (var text in texts)
        {
            var row = rows.FirstOrDefault(r => r.Locale == text.Locale);
            if (row is null)
                db.AssistantTexts.Add(row = new AssistantText { Locale = text.Locale });
            row.Greeting = text.Greeting?.Trim() ?? "";
            row.Knowledge = text.Knowledge?.Trim() ?? "";
        }
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await TextsAsync(cancellationToken));
    }

    private async Task<IReadOnlyList<AssistantTextView>> TextsAsync(CancellationToken cancellationToken)
    {
        var rows = await db.AssistantTexts.AsNoTracking().ToDictionaryAsync(t => t.Locale, cancellationToken);
        return store.Value.LocaleList.Select(l => rows.GetValueOrDefault(l) is { } row ? new AssistantTextView(l, row.Greeting, row.Knowledge) : new AssistantTextView(l, "", "")).ToList();
    }
}
