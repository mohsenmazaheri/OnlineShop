using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Assistant;
using OnlineShop.Infrastructure.Assistant;

namespace OnlineShop.UnitTests.Infrastructure;

/// <summary>The real agent against a stand-in for Ollama's HTTP API: what goes out, the tool round, and what comes back.</summary>
public sealed class OllamaAssistantAgentTests
{
    private sealed class FakeOllama(params string[] answers) : HttpMessageHandler, IHttpClientFactory
    {
        private int _next;

        public List<JsonElement> Requests { get; } = [];
        public string Tags { get; set; } = """{"models":[{"name":"qwen3.5:4b"}]}""";
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/tags")
                return new HttpResponseMessage(Status) { Content = new StringContent(Tags, Encoding.UTF8, "application/json") };
            Assert.Equal("/api/chat", request.RequestUri.AbsolutePath);
            Requests.Add(JsonElement.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(Status) { Content = new StringContent(answers[Math.Min(_next++, answers.Length - 1)], Encoding.UTF8, "application/x-ndjson") };
        }
    }

    private static string Lines(params string[] messages) => string.Join('\n', messages
        .Select(m => $$"""{"model":"qwen3.5:4b","created_at":"2026-12-23T09:00:00Z","message":{{m}},"done":false}""")
        .Append("""{"model":"qwen3.5:4b","created_at":"2026-12-23T09:00:01Z","message":{"role":"assistant","content":""},"done":true,"done_reason":"stop","prompt_eval_count":50,"eval_count":9}""")) + "\n";

    private static OllamaAssistantAgent Agent(FakeOllama server, string model = "qwen3.5:4b") =>
        new(server, Options.Create(new AssistantOptions { Provider = "Ollama", Url = "http://ollama:11434", Model = model, ContextTokens = 8192, MaxAnswerTokens = 300 }), NullLoggerFactory.Instance);

    private static AssistantPrompt Prompt(List<string> calls) => new("Rules of the shop", [new(true, "Hi"), new(false, "Hello"), new(true, "گوشی دارید؟")],
    [
        new AssistantTool("search_products", "Find products", JsonElement.Parse("""{"type":"object","properties":{"query":{"type":"string"}}}"""), (arguments, _) =>
        {
            calls.Add(arguments.GetProperty("query").GetString()!);
            return Task.FromResult("""{"found":1,"products":[{"name":"گوشی"}]}""");
        }),
    ], "fa");

    [Fact]
    public async Task Calls_the_shops_tool_and_streams_only_the_answer_after_it()
    {
        var server = new FakeOllama(
            Lines("""{"role":"assistant","content":"Let me look. "}""", """{"role":"assistant","content":"","tool_calls":[{"function":{"name":"search_products","arguments":{"query":"گوشی"}}}]}"""),
            Lines("""{"role":"assistant","content":"بله، "}""", """{"role":"assistant","content":"داریم."}"""));
        using var agent = Agent(server);
        var calls = new List<string>();
        var shown = new List<string?>();

        var run = await agent.RunAsync(Prompt(calls), (text, _) =>
        {
            shown.Add(text);
            return Task.CompletedTask;
        });

        Assert.Equal("بله، داریم.", run.Text);
        Assert.Equal(["Let me look. ", null, "بله، ", "داریم."], shown);
        Assert.Equal(["گوشی"], calls);
        Assert.Equal((100L, 18L), (run.InputTokens, run.OutputTokens));

        var first = server.Requests[0];
        Assert.Equal(("qwen3.5:4b", true, false), (first.GetProperty("model").GetString(), first.GetProperty("stream").GetBoolean(), first.GetProperty("think").GetBoolean()));
        Assert.Equal((8192, 300), (first.GetProperty("options").GetProperty("num_ctx").GetInt32(), first.GetProperty("options").GetProperty("num_predict").GetInt32()));
        Assert.Equal(["system", "user", "assistant", "user"], first.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()));
        Assert.Equal("search_products", first.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        // The tool's result goes back as a plain text of JSON, Persian letters unescaped.
        var result = server.Requests[1].GetProperty("messages").EnumerateArray().Last();
        Assert.Equal("tool", result.GetProperty("role").GetString());
        Assert.Contains("گوشی", result.GetProperty("content").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_broken_server_is_one_kind_of_failure_and_frees_its_place()
    {
        var server = new FakeOllama("{}") { Status = HttpStatusCode.InternalServerError };
        using var agent = Agent(server);
        for (var i = 0; i < 2; i++)
            await Assert.ThrowsAsync<AssistantUnavailableException>(() => agent.RunAsync(Prompt([]), (_, _) => Task.CompletedTask));
    }

    [Fact]
    public async Task Tells_whether_the_model_is_there()
    {
        using var ready = Agent(new FakeOllama());
        Assert.Equal((AssistantHealth.Ready, "qwen3.5:4b"), (await ready.CheckAsync(), ready.Model));
        using var missing = Agent(new FakeOllama(), "other");
        Assert.Equal(AssistantHealth.ModelMissing, await missing.CheckAsync());
        using var down = Agent(new FakeOllama { Status = HttpStatusCode.BadGateway });
        Assert.Equal(AssistantHealth.Unreachable, await down.CheckAsync());
    }

    [Theory]
    [InlineData("None", "http://ollama:11434", true, false)]
    [InlineData("ollama", "http://ollama:11434", true, true)]
    [InlineData("OpenAI", "http://ollama:11434", false, false)]
    [InlineData("Ollama", "ollama:11434", false, true)]
    public void Options_name_ollama_or_nothing(string provider, string url, bool valid, bool configured)
    {
        var options = new AssistantOptions { Provider = provider, Url = url };
        Assert.Equal(valid, !options.Validate(new System.ComponentModel.DataAnnotations.ValidationContext(options)).Any());
        Assert.Equal(configured, options.IsConfigured);
    }
}
