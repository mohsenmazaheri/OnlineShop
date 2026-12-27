using System.ComponentModel.DataAnnotations;

namespace OnlineShop.Application.Assistant;

/// <summary>
/// The AI assistant (<c>Features.Feature.Assistant</c>): an open-source model on the shop's own server, reached through Ollama.
/// No question leaves the shop and nobody bills by the word, so the limits below only protect the server.
/// </summary>
public sealed class AssistantOptions : IValidatableObject
{
    public const string SectionName = "Assistant";
    public const string None = "None";
    public const string Ollama = "Ollama";

    /// <summary><see cref="None"/> (off) or <see cref="Ollama"/>.</summary>
    [Required]
    public string Provider { get; set; } = None;

    /// <summary>Where Ollama listens (the compose stack's own service by default); never a public address.</summary>
    [Required]
    public string Url { get; set; } = "http://localhost:11434";

    /// <summary>A model Ollama has (<c>ollama pull</c>) that can use tools.</summary>
    [Required]
    public string Model { get; set; } = "qwen3.5:4b";

    /// <summary>How much the model may read at once: instructions, conversation and what its tools found.</summary>
    [Range(4096, 131_072)]
    public int ContextTokens { get; set; } = 12_288;

    [Range(100, 4000)]
    public int MaxAnswerTokens { get; set; } = 700;

    /// <summary>How long one answer may take, tools included.</summary>
    [Range(10, 600)]
    public int TimeoutSeconds { get; set; } = 180;

    /// <summary>Answers written at the same moment; more questions wait for their turn.</summary>
    [Range(1, 32)]
    public int MaxConcurrent { get; set; } = 1;

    [Range(1, 1000)]
    public int CustomerQuestionsPerDay { get; set; } = 60;

    [Range(1, 1000)]
    public int GuestQuestionsPerDay { get; set; } = 20;

    [Range(1, 1_000_000)]
    public int ShopQuestionsPerDay { get; set; } = 2000;

    public bool IsConfigured => string.Equals(Provider?.Trim(), Ollama, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsConfigured && !string.Equals(Provider?.Trim(), None, StringComparison.OrdinalIgnoreCase))
            yield return new ValidationResult($"Use {None} or {Ollama}.", [nameof(Provider)]);
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
            yield return new ValidationResult("The address of Ollama must be an absolute http or https URL.", [nameof(Url)]);
    }
}
