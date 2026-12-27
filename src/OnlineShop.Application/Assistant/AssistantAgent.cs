using System.Text.Json;

namespace OnlineShop.Application.Assistant;

/// <summary>Something the model may ask the shop for. Tools only read; the model can change nothing.</summary>
/// <param name="Schema">JSON schema of the arguments.</param>
/// <param name="RunAsync">Runs it with the visitor's own rights and answers JSON for the model.</param>
public sealed record AssistantTool(string Name, string Description, JsonElement Schema, Func<JsonElement, CancellationToken, Task<string>> RunAsync);

/// <summary>An earlier message, or the question to answer (the last one).</summary>
public sealed record AssistantTurn(bool FromCustomer, string Text);

/// <summary>All the model gets for one answer.</summary>
public sealed record AssistantPrompt(string Instructions, IReadOnlyList<AssistantTurn> Turns, IReadOnlyList<AssistantTool> Tools, string Locale);

/// <summary>What the model wrote, and the tokens it read and wrote for it (0: not told).</summary>
public sealed record AssistantRun(string Text, long InputTokens, long OutputTokens);

/// <summary>Whether the model can answer now.</summary>
public enum AssistantHealth
{
    Ready,

    /// <summary>Ollama does not answer at the configured address.</summary>
    Unreachable,

    /// <summary>Ollama answers but does not have the configured model (<c>ollama pull</c>).</summary>
    ModelMissing,

    /// <summary>A demo shop without a model: scripted answers over the real catalogue.</summary>
    Demo,
}

/// <summary>Writes an answer with a language model, letting it use the tools as often as it needs (within limits).</summary>
public interface IAssistantAgent
{
    /// <summary>The model's name for the staff.</summary>
    string Model { get; }

    /// <param name="onText">
    /// Gets the answer piece by piece while it is written; null: what came so far was only a lead-in to a tool, the answer
    /// starts now.
    /// </param>
    /// <exception cref="AssistantUnavailableException">The model cannot be reached or failed.</exception>
    Task<AssistantRun> RunAsync(AssistantPrompt prompt, Func<string?, CancellationToken, Task> onText, CancellationToken cancellationToken = default);

    Task<AssistantHealth> CheckAsync(CancellationToken cancellationToken = default);
}

public sealed class AssistantUnavailableException : Exception
{
    public AssistantUnavailableException()
    {
    }

    public AssistantUnavailableException(string message)
        : base(message)
    {
    }

    public AssistantUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
