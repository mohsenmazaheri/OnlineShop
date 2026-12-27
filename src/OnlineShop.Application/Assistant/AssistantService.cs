using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Catalog;
using OnlineShop.Application.Common;
using OnlineShop.Application.Features;
using OnlineShop.Application.Sales;
using OnlineShop.Application.Settings;
using OnlineShop.Domain.Assistant;

namespace OnlineShop.Application.Assistant;

/// <summary>
/// The customer's side of the AI assistant. A conversation is found by its visitor (account or cookie token), never by
/// an id from the browser. Asking has two steps, so a refusal is an ordinary error and only an answer is streamed:
/// <see cref="AskAsync"/> checks and keeps the question, <see cref="AnswerAsync"/> lets the model answer it.
/// </summary>
public sealed partial class AssistantService(
    IApplicationDbContext db,
    AssistantToolbox toolbox,
    IAssistantAgent agent,
    IProductQueries products,
    IStoreFeatures features,
    StoreTime time,
    IOptions<AssistantOptions> options,
    IOptions<StoreOptions> store,
    TimeProvider clock,
    ILogger<AssistantService> logger)
{
    /// <summary>How long a conversation goes on after its last word; later the window starts empty.</summary>
    public static readonly TimeSpan GoesOn = TimeSpan.FromHours(24);

    /// <summary>Earlier messages the model reads with a question.</summary>
    private const int Remembered = 8;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private bool On => features.IsOn(Feature.Assistant);

    public async Task<Result<AssistantView>> GetAsync(AssistantVisitor visitor, string? locale, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        if (!On)
            return Off();
        var language = store.Value.ContentLocale(locale);
        var greeting = await db.AssistantTexts.AsNoTracking().Where(t => t.Locale == language).Select(t => t.Greeting).FirstOrDefaultAsync(cancellationToken);
        var conversation = await FindAsync(visitor, cancellationToken);
        var messages = conversation is null ? [] : await db.AssistantMessages.AsNoTracking().Where(m => m.ConversationId == conversation.Id).OrderBy(m => m.Number).ToListAsync(cancellationToken);
        return new AssistantView(string.IsNullOrWhiteSpace(greeting) ? null : greeting, visitor.UserId is not null,
            conversation?.BusyUntilUtc > Now, await ViewsAsync(products, messages, language, cancellationToken));
    }

    /// <summary>Takes a question: within the limits, and only when no other answer is being written for the visitor.</summary>
    public async Task<Result<AssistantAsk>> AskAsync(AssistantVisitor visitor, AskAssistantRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(visitor);
        ArgumentNullException.ThrowIfNull(request);
        if (!On)
            return Off();
        if (request.Body?.Trim() is not { Length: > 0 and <= AssistantMessage.QuestionMaxLength } body)
            return AppError.Validation(AssistantErrors.QuestionRequired, $"Write a question of at most {AssistantMessage.QuestionMaxLength} characters.");
        if (await IsOverLimitAsync(visitor, cancellationToken))
            return AppError.TooManyRequests(AssistantErrors.Limit, "No more questions today.");

        var locale = store.Value.ContentLocale(request.Locale);
        var conversation = await FindAsync(visitor, cancellationToken);
        string? token = null;
        if (conversation is null || conversation.LastNumber + 2 > AssistantConversation.MaxMessages)
        {
            token = visitor.UserId is null ? visitor.GuestToken ?? CartService.NewGuestToken() : null;
            if (conversation is not null)
                await db.AssistantConversations.Where(c => c.Id == conversation.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.EndedUtc, Now), cancellationToken);
            conversation = new AssistantConversation
            {
                CustomerId = visitor.UserId, GuestTokenHash = token is null ? null : CartService.HashToken(token), Locale = locale, LastMessageUtc = Now,
            };
            db.AssistantConversations.Add(conversation);
            await db.SaveChangesAsync(cancellationToken);
        }

        // The question and its answer take the next two numbers.
        var now = Now;
        var until = now.AddSeconds(options.Value.TimeoutSeconds + 5);
        var claimed = await db.AssistantConversations.Where(c => c.Id == conversation.Id && (c.BusyUntilUtc == null || c.BusyUntilUtc < now))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastNumber, c => c.LastNumber + 2).SetProperty(c => c.BusyUntilUtc, until).SetProperty(c => c.LastMessageUtc, now), cancellationToken);
        if (claimed == 0)
            return AppError.Conflict(AssistantErrors.Busy, "Wait for the answer first.");
        var number = await db.AssistantConversations.AsNoTracking().Where(c => c.Id == conversation.Id).Select(c => c.LastNumber).SingleAsync(cancellationToken) - 1;
        db.AssistantMessages.Add(new AssistantMessage { ConversationId = conversation.Id, Number = number, FromCustomer = true, Body = body });
        await db.SaveChangesAsync(cancellationToken);
        await AssistantDays.AddAsync(db, time.Today, d => d.Questions++, cancellationToken);
        return new AssistantAsk(conversation.Id, number, locale, request.Currency?.Trim().ToUpperInvariant(), visitor.UserId, visitor.GuestToken is null ? token : null);
    }

    /// <summary>Lets the model answer a question of <see cref="AskAsync"/> and keeps the answer, whether or not the visitor still waits.</summary>
    /// <param name="onText">Gets the sentences that may be shown; null: what came so far is replaced.</param>
    public async Task<Result<AssistantMessageView>> AnswerAsync(AssistantAsk ask, Func<string?, CancellationToken, Task> onText, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(onText);
        var started = clock.GetTimestamp();
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var timer = clock.CreateTimer(_ => limit.Cancel(), null, TimeSpan.FromSeconds(options.Value.TimeoutSeconds), Timeout.InfiniteTimeSpan);
            var desk = await toolbox.OpenAsync(new AssistantAsker(ask.UserId, ask.Locale, ask.Currency), limit.Token);
            var knowledge = await db.AssistantTexts.AsNoTracking().Where(t => t.Locale == ask.Locale).Select(t => t.Knowledge).FirstOrDefaultAsync(limit.Token) ?? "";
            var turns = await db.AssistantMessages.AsNoTracking().Where(m => m.ConversationId == ask.ConversationId && m.Number <= ask.Number && m.Body != "")
                .OrderByDescending(m => m.Number).Take(Remembered + 1).Select(m => new AssistantTurn(m.FromCustomer, m.Body)).ToListAsync(limit.Token);
            turns.Reverse();
            foreach (var turn in turns)
                desk.Money.Allow(turn.Text);
            desk.Money.Allow(knowledge);

            var answer = new AssistantAnswer(desk.Money);
            var instructions = AssistantInstructions.For(await toolbox.ShopAsync(desk, knowledge, limit.Token));
            var run = await agent.RunAsync(new AssistantPrompt(instructions, turns, desk.Tools, ask.Locale), async (piece, ct) =>
            {
                if (piece is null)
                {
                    answer.Restart();
                    await onText(null, ct);
                }
                else if (answer.Push(piece) is { Length: > 0 } ready)
                {
                    await onText(ready, ct);
                }
            }, limit.Token);

            var text = answer.Finish(run.Text, AssistantMessage.BodyMaxLength);
            // Everything it wrote was made up, or it wrote nothing: "I do not know that" in the reader's language.
            var unanswered = text.Length == 0 || desk.FoundNothing;
            var message = new AssistantMessage
            {
                ConversationId = ask.ConversationId,
                Number = ask.Number + 1,
                Body = text,
                Products = text.Length == 0 ? "" : string.Join(',', desk.ToShow(text)),
                Unanswered = unanswered,
                OfferHuman = desk.OfferHuman || unanswered,
            };
            db.AssistantMessages.Add(message);
            await db.SaveChangesAsync(cancellationToken);
            var took = (long)clock.GetElapsedTime(started).TotalMilliseconds;
            await AssistantDays.AddAsync(db, time.Today, d =>
            {
                d.Answers++;
                d.Unanswered += unanswered ? 1 : 0;
                d.InputTokens += run.InputTokens;
                d.OutputTokens += run.OutputTokens;
                d.AnswerMilliseconds += took;
            }, cancellationToken);
            return (await ViewsAsync(products, [message], ask.Locale, cancellationToken))[0];
        }
        catch (Exception ex) when (ex is AssistantUnavailableException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogFailed(logger, ex.Message);
            await AssistantDays.AddAsync(db, time.Today, d => d.Failed++, cancellationToken);
            return AppError.Conflict(AssistantErrors.Failed, "The assistant did not answer; try again or write to the shop.");
        }
        finally
        {
            await db.AssistantConversations.Where(c => c.Id == ask.ConversationId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.BusyUntilUtc, (DateTime?)null).SetProperty(c => c.LastMessageUtc, Now), CancellationToken.None);
        }
    }

    /// <summary>"Did this help?" about one answer; the last word counts.</summary>
    public async Task<Result<bool>> RateAsync(AssistantVisitor visitor, int number, RateAssistantRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!On)
            return Off();
        var message = await FindAsync(visitor, cancellationToken) is { } conversation
            ? await db.AssistantMessages.FirstOrDefaultAsync(m => m.ConversationId == conversation.Id && m.Number == number && !m.FromCustomer, cancellationToken) : null;
        if (message is null)
            return AppError.NotFound(AssistantErrors.NotFound, "No such answer.");
        if (message.Helpful == request.Helpful)
            return true;
        var before = message.Helpful;
        message.Helpful = request.Helpful;
        await db.SaveChangesAsync(cancellationToken);
        await AssistantDays.AddAsync(db, time.DateOf(message.CreatedUtc), d =>
        {
            d.Helpful += (request.Helpful ? 1 : 0) - (before == true ? 1 : 0);
            d.NotHelpful += (request.Helpful ? 0 : 1) - (before == false ? 1 : 0);
        }, cancellationToken);
        return true;
    }

    /// <summary>Starts over: the window is empty, the conversation is kept for the shop until its time is up.</summary>
    public async Task<Result<bool>> EndAsync(AssistantVisitor visitor, CancellationToken cancellationToken = default)
    {
        if (!On)
            return Off();
        if (await FindAsync(visitor, cancellationToken) is { } conversation)
            await db.AssistantConversations.Where(c => c.Id == conversation.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.EndedUtc, Now), cancellationToken);
        return true;
    }

    /// <summary>A guest who signs in keeps the conversation: it becomes the account's, and the cookie's token stops working.</summary>
    public async Task ClaimAsync(string userId, string guestToken, CancellationToken cancellationToken = default)
    {
        var hash = CartService.HashToken(guestToken);
        await db.AssistantConversations.Where(c => c.GuestTokenHash == hash && c.CustomerId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.CustomerId, userId).SetProperty(c => c.GuestTokenHash, (string?)null), cancellationToken);
    }

    /// <summary>Messages as people see them, the products under them with this moment's price and stock.</summary>
    internal static async Task<IReadOnlyList<AssistantMessageView>> ViewsAsync(IProductQueries products, IReadOnlyList<AssistantMessage> messages, string locale, CancellationToken cancellationToken)
    {
        var numbers = messages.ToDictionary(m => m.Id, m => m.Products.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => long.Parse(n, CultureInfo.InvariantCulture)).ToList());
        var cards = new Dictionary<long, ProductCard>();
        foreach (var some in numbers.Values.SelectMany(n => n).Distinct().Chunk(ProductQueries.MaxCards))
        {
            foreach (var card in await products.CardsByNumberAsync(some, locale, cancellationToken))
                cards[card.Number] = card;
        }
        return messages.Select(m => new AssistantMessageView(m.Number, m.FromCustomer, m.Body, numbers[m.Id].Where(cards.ContainsKey).Select(n => cards[n]).ToList(),
            m.OfferHuman, m.Helpful, m.CreatedUtc)).ToList();
    }

    private async Task<bool> IsOverLimitAsync(AssistantVisitor visitor, CancellationToken cancellationToken)
    {
        var today = time.Today;
        if (await db.AssistantDays.AsNoTracking().Where(d => d.Day == today).Select(d => d.Questions).FirstOrDefaultAsync(cancellationToken) >= options.Value.ShopQuestionsPerDay)
            return true;
        if (visitor.IsNobody)
            return false;
        var since = time.StartUtc(today);
        var mine = Own(visitor).Select(c => c.Id);
        return await db.AssistantMessages.CountAsync(m => m.FromCustomer && m.CreatedUtc >= since && mine.Contains(m.ConversationId), cancellationToken)
            >= (visitor.UserId is null ? options.Value.GuestQuestionsPerDay : options.Value.CustomerQuestionsPerDay);
    }

    private async Task<AssistantConversation?> FindAsync(AssistantVisitor visitor, CancellationToken cancellationToken)
    {
        if (visitor.IsNobody)
            return null;
        var since = Now - GoesOn;
        return await Own(visitor).AsNoTracking().Where(c => c.EndedUtc == null && c.LastMessageUtc > since).OrderByDescending(c => c.LastMessageUtc).FirstOrDefaultAsync(cancellationToken);
    }

    private IQueryable<AssistantConversation> Own(AssistantVisitor visitor)
    {
        if (visitor.UserId is { } userId)
            return db.AssistantConversations.Where(c => c.CustomerId == userId);
        var hash = CartService.HashToken(visitor.GuestToken!);
        return db.AssistantConversations.Where(c => c.GuestTokenHash == hash && c.CustomerId == null);
    }

    private static AppError Off() => AppError.NotFound(AssistantErrors.Unavailable, "This shop has no assistant.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "The assistant's model did not answer: {Reason}")]
    private static partial void LogFailed(ILogger logger, string reason);
}
