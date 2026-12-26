using OnlineShop.Application.Catalog;

namespace OnlineShop.Application.Assistant;

/// <summary>Stable error codes of the assistant (translated by the web app under assistant.errors).</summary>
public static class AssistantErrors
{
    public const string Unavailable = "assistant.unavailable";
    public const string QuestionRequired = "assistant.question_required";
    public const string Limit = "assistant.limit";
    public const string Busy = "assistant.busy";
    public const string Failed = "assistant.failed";
    public const string NotFound = "assistant.not_found";
    public const string TextTooLong = "assistant.text_too_long";
}

/// <summary>Who is asking: the signed-in customer, else the guest with this cookie token, else somebody new.</summary>
public sealed record AssistantVisitor(string? UserId, string? GuestToken)
{
    public bool IsNobody => UserId is null && string.IsNullOrEmpty(GuestToken);
}

/// <param name="Body">Light marks only (bold, lists); empty in an answer: it knows nothing about that.</param>
/// <param name="Products">Shown under an answer, with the price and stock of this moment.</param>
/// <param name="OfferHuman">The answer proposes a person of the shop.</param>
public sealed record AssistantMessageView(
    int Number, bool FromCustomer, string Body, IReadOnlyList<ProductCard> Products, bool OfferHuman, bool? Helpful, DateTime SentUtc);

/// <summary>The assistant's window.</summary>
/// <param name="Greeting">The shop's own greeting (null: the built-in one).</param>
/// <param name="SignedIn">It can look up the visitor's own orders.</param>
/// <param name="Writing">An answer is being written (the visitor left the page meanwhile, or has another tab).</param>
public sealed record AssistantView(string? Greeting, bool SignedIn, bool Writing, IReadOnlyList<AssistantMessageView> Messages);

/// <param name="Currency">The currency the visitor sees prices in; unknown: the language's own.</param>
public sealed record AskAssistantRequest(string Body, string? Locale = null, string? Currency = null);

public sealed record RateAssistantRequest(bool Helpful);

/// <summary>A question that was accepted and waits for its answer; the token is for a new guest's cookie.</summary>
public sealed record AssistantAsk(Guid ConversationId, int Number, string Locale, string? Currency, string? UserId, string? NewGuestToken);

/// <summary>The panel's overview: the model, the last days in numbers, and the shop's texts.</summary>
/// <param name="Available">The assistant is turned on.</param>
/// <param name="AverageSeconds">The average time of an answer (null: none yet).</param>
public sealed record AssistantOverview(
    bool Available, string Model, AssistantHealth Health, int Days, int Questions, int Answers, int Unanswered, int Failed, int Helpful, int NotHelpful,
    int? AverageSeconds, long InputTokens, long OutputTokens, IReadOnlyList<AssistantTextView> Texts);

public sealed record AssistantTextView(string Locale, string Greeting, string Knowledge);

public sealed record SaveAssistantTextsRequest(IReadOnlyList<AssistantTextView> Texts);

/// <summary>Which questions the panel lists.</summary>
public enum AssistantFilter
{
    All,

    /// <summary>Nothing was found for them, or no answer came at all.</summary>
    Unanswered,

    /// <summary>The customer said the answer did not help.</summary>
    NotHelpful,
}

/// <param name="Answered">An answer that found something.</param>
public sealed record AssistantQuestionView(Guid ConversationId, string Question, string Locale, DateTime AskedUtc, bool Answered, bool? Helpful);

public sealed record AssistantQuestionPage(IReadOnlyList<AssistantQuestionView> Items, int Total, int Page, int PageSize);

/// <param name="CustomerId">The signed-in customer (null: a guest).</param>
public sealed record AssistantConversationView(Guid Id, string? CustomerId, string Locale, DateTime StartedUtc, IReadOnlyList<AssistantMessageView> Messages);
