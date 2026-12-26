using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using OnlineShop.Application.Assistant;

namespace OnlineShop.Infrastructure.Assistant;

/// <summary>
/// The assistant's agent: Microsoft Agent Framework over a model of the shop's own Ollama server. It keeps no state of
/// its own (the conversation comes with every call), answers a set number of questions at a time, and gets no tools but
/// the shop's read-only ones.
/// </summary>
public sealed partial class OllamaAssistantAgent(IHttpClientFactory http, IOptions<AssistantOptions> options, ILoggerFactory loggers) : IAssistantAgent, IDisposable
{
    public const string HttpClientName = "assistant";

    /// <summary>How often the model may go back to the tools for one answer.</summary>
    private const int MaxToolRounds = 6;

    private readonly SemaphoreSlim _places = new(options.Value.MaxConcurrent, options.Value.MaxConcurrent);
    private readonly ILogger _logger = loggers.CreateLogger<OllamaAssistantAgent>();

    public string Model => options.Value.Model;

    public async Task<AssistantRun> RunAsync(AssistantPrompt prompt, Func<string?, CancellationToken, Task> onText, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(onText);
        await _places.WaitAsync(cancellationToken);
        try
        {
            using var client = Client();
            var agent = Agent(client, prompt);
            var text = new StringBuilder();
            long input = 0, output = 0;
            await foreach (var update in agent.RunStreamingAsync(
                prompt.Turns.Select(t => new ChatMessage(t.FromCustomer ? ChatRole.User : ChatRole.Assistant, t.Text)).ToList(), cancellationToken: cancellationToken))
            {
                foreach (var content in update.Contents)
                {
                    switch (content)
                    {
                        case FunctionCallContent when text.Length > 0:
                            // "Let me look …" before a tool is no part of the answer.
                            text.Clear();
                            await onText(null, cancellationToken);
                            break;
                        case TextContent { Text.Length: > 0 } piece:
                            text.Append(piece.Text);
                            await onText(piece.Text, cancellationToken);
                            break;
                        case UsageContent usage:
                            input += usage.Details.InputTokenCount ?? 0;
                            output += usage.Details.OutputTokenCount ?? 0;
                            break;
                    }
                }
            }
            return new AssistantRun(text.ToString(), input, output);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or OllamaSharp.Models.Exceptions.OllamaException)
        {
            throw new AssistantUnavailableException($"Ollama at {options.Value.Url} failed: {ex.Message}", ex);
        }
        finally
        {
            _places.Release();
        }
    }

    public async Task<AssistantHealth> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var client = http.CreateClient(HttpClientName);
            var tags = await client.GetFromJsonAsync<Tags>(new Uri(new Uri(options.Value.Url), "/api/tags"), limit.Token);
            var wanted = Model.Contains(':', StringComparison.Ordinal) ? Model : $"{Model}:latest";
            return tags?.Models?.Any(m => string.Equals(m.Name, wanted, StringComparison.OrdinalIgnoreCase)) == true ? AssistantHealth.Ready : AssistantHealth.ModelMissing;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogUnreachable(_logger, options.Value.Url, ex.Message);
            return AssistantHealth.Unreachable;
        }
    }

    public void Dispose() => _places.Dispose();

    private IChatClient Client()
    {
        var web = http.CreateClient(HttpClientName);
        web.BaseAddress = new Uri(options.Value.Url);
        return new ChatClientBuilder(new OllamaApiClient(web, Model))
            .UseFunctionInvocation(loggers, c =>
            {
                c.MaximumIterationsPerRequest = MaxToolRounds;
                // The tools share one database connection.
                c.AllowConcurrentInvocation = false;
            })
            .Build();
    }

    private ChatClientAgent Agent(IChatClient client, AssistantPrompt prompt)
    {
        var chat = new ChatOptions
        {
            Instructions = prompt.Instructions,
            Tools = prompt.Tools.Select(AITool (t) => new ToolFunction(t)).ToList(),
            // Close to the facts, not creative.
            Temperature = 0.2f,
            MaxOutputTokens = options.Value.MaxAnswerTokens,
        };
        chat.AddOllamaOption(OllamaOption.NumCtx, options.Value.ContextTokens);
        // Thinking aloud first would take a small server a minute more for every answer.
        chat.AddOllamaOption(OllamaOption.Think, false);
        return new ChatClientAgent(client, new ChatClientAgentOptions { Name = "shop-assistant", ChatOptions = chat, UseProvidedChatClientAsIs = true }, loggers);
    }

    /// <summary>One of the shop's tools as the framework calls it.</summary>
    private sealed class ToolFunction(AssistantTool tool) : AIFunction
    {
        public override string Name => tool.Name;

        public override string Description => tool.Description;

        public override JsonElement JsonSchema => tool.Schema;

        protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
            await tool.RunAsync(JsonSerializer.SerializeToElement(arguments.ToDictionary(a => a.Key, a => a.Value)), cancellationToken);
    }

    private sealed record Tags([property: JsonPropertyName("models")] IReadOnlyList<Tag>? Models);

    private sealed record Tag([property: JsonPropertyName("name")] string? Name);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The assistant's Ollama server at {Url} does not answer: {Reason}")]
    private static partial void LogUnreachable(ILogger logger, string url, string reason);
}
