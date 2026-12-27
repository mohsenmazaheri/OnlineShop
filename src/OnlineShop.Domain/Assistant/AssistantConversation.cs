using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Assistant;

/// <summary>
/// What one visitor asked the shop's AI assistant in a row. The customer's account (<see cref="CustomerId"/>) or, for a
/// guest, the hash of the random token in the guest's cookie says whose it is. Personal data: exported and erased with
/// the account, and deleted for everyone some weeks after the last word; only the counts of
/// <see cref="AssistantDay"/> stay.
/// </summary>
public sealed class AssistantConversation : BaseEntity
{
    /// <summary>Messages one conversation may have; the next question starts a new one.</summary>
    public const int MaxMessages = 100;

    /// <summary>The signed-in customer (null: a guest, until they sign in).</summary>
    public string? CustomerId { get; set; }

    /// <summary>SHA-256 of the guest's cookie token; null for an account's conversation.</summary>
    public string? GuestTokenHash { get; set; }

    /// <summary>The page language it was started in.</summary>
    public string Locale { get; set; } = string.Empty;

    /// <summary>The number of the newest message (a question takes two: itself and its answer).</summary>
    public int LastNumber { get; set; }

    public DateTime LastMessageUtc { get; set; }

    /// <summary>An answer is being written until then at the latest: one question at a time.</summary>
    public DateTime? BusyUntilUtc { get; set; }

    /// <summary>The customer started over; it is not shown to them any more.</summary>
    public DateTime? EndedUtc { get; set; }
}

/// <summary>A question of the customer or an answer of the assistant, numbered within its conversation.</summary>
public sealed class AssistantMessage : BaseEntity
{
    /// <summary>The longest question.</summary>
    public const int QuestionMaxLength = 500;

    public const int BodyMaxLength = 4000;
    public const int ProductsMaxLength = 200;

    public Guid ConversationId { get; set; }

    /// <summary>1, 2, 3 … within the conversation; the number of a question nobody answered is left out.</summary>
    public int Number { get; set; }

    /// <summary>Asked by the customer; otherwise the assistant's answer.</summary>
    public bool FromCustomer { get; set; }

    /// <summary>The text (light marks: bold and lists); an empty answer means "I do not know that" in the reader's language.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Public numbers of the products shown under the answer, comma separated; prices are read live.</summary>
    public string Products { get; set; } = string.Empty;

    /// <summary>An answer that found nothing in the shop's data: the owner's list of what to add.</summary>
    public bool Unanswered { get; set; }

    /// <summary>The answer proposes a person of the shop.</summary>
    public bool OfferHuman { get; set; }

    /// <summary>The customer's word on the answer; null when they did not say.</summary>
    public bool? Helpful { get; set; }
}

/// <summary>One shop day of the assistant in numbers (no personal data; kept when the conversations are gone).</summary>
public sealed class AssistantDay
{
    public DateOnly Day { get; set; }

    public int Questions { get; set; }

    public int Answers { get; set; }

    /// <summary>Answers that found nothing in the shop's data.</summary>
    public int Unanswered { get; set; }

    /// <summary>Questions the model did not answer (not reachable, too slow).</summary>
    public int Failed { get; set; }

    public int Helpful { get; set; }

    public int NotHelpful { get; set; }

    /// <summary>Tokens the model read and wrote, and how long its answers took together.</summary>
    public long InputTokens { get; set; }

    public long OutputTokens { get; set; }

    public long AnswerMilliseconds { get; set; }
}

/// <summary>What the shop tells its assistant in one language: the greeting, and facts that stand nowhere else in the shop.</summary>
public sealed class AssistantText
{
    public const int GreetingMaxLength = 300;
    public const int KnowledgeMaxLength = 3000;

    public string Locale { get; set; } = string.Empty;

    /// <summary>Shown first in the window; empty: the built-in greeting.</summary>
    public string Greeting { get; set; } = string.Empty;

    /// <summary>Facts and rules for answers, in the shop's own words ("we repair phones, 2 working days").</summary>
    public string Knowledge { get; set; } = string.Empty;
}
