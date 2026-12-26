using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Assistant;
using OnlineShop.Application.Search;
using OnlineShop.Infrastructure.Assistant;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>The assistant over HTTP on the real database; the demo's script stands in for the model.</summary>
public sealed class AssistantApiTests(AssistantApiTests.AssistantFactory factory) : IClassFixture<AssistantApiTests.AssistantFactory>
{
    public sealed class AssistantFactory : ApiFactory
    {
        public const string Email = "assistant-owner@shop.test";
        public const string Password = "assistant shop pass 2026"; // test-only value for this throwaway database

        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Database:AdminEmail"] = Email,
            ["Database:AdminPassword"] = Password,
            ["DemoCatalog:Enabled"] = "true",
            ["Assistant:Provider"] = "Ollama",
            ["Assistant:GuestQuestionsPerDay"] = "3",
            ["RateLimiting:AssistantPermitPerWindow"] = "1000",
            ["RateLimiting:AssistantPermitPerDay"] = "1000",
        };

        protected override void ConfigureServices(IServiceCollection services) =>
            services.Replace(ServiceDescriptor.Singleton<IAssistantAgent, ScriptedAssistantAgent>());

        /// <summary>The demo's products, ready to be searched.</summary>
        public async Task IndexAsync()
        {
            using var scope = Services.CreateScope();
            var index = scope.ServiceProvider.GetRequiredService<SearchIndexService>();
            while (await index.ProcessOutboxAsync() > 0) { }
        }
    }

    private const string Path = "/api/v1/assistant";
    private const string Desk = "/api/v1/admin/assistant";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    /// <summary>Asks and reads the stream to its end.</summary>
    internal static async Task<AssistantMessageView> AskAsync(HttpClient client, string question, string locale)
    {
        using var response = await client.PostAsJsonAsync($"{Path}/messages", new AskAssistantRequest(question, locale));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);
        var last = body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Last(p => p.StartsWith("data: ", StringComparison.Ordinal))[6..];
        using var done = JsonDocument.Parse(last);
        Assert.True(done.RootElement.GetProperty("type").GetString() == "done", last);
        return done.RootElement.GetProperty("message").Deserialize<AssistantMessageView>(Json)!;
    }

    [Fact]
    public async Task A_guest_asks_and_the_staff_see_what_was_asked()
    {
        await factory.IndexAsync();
        using var guest = factory.CreateClient();
        using var stranger = factory.CreateClient();
        using var admin = factory.CreateClient();
        (await admin.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(AssistantFactory.Email, AssistantFactory.Password, false))).EnsureSuccessStatusCode();

        var answer = await AskAsync(guest, "گوشی دارید؟", "fa");
        Assert.NotEmpty(answer.Products);
        Assert.All(answer.Products, p => Assert.True(p.Price > 0));
        Assert.Equal(["گوشی دارید؟", answer.Body], (await GetAsync<AssistantView>(guest, $"{Path}?locale=fa")).Messages.Select(m => m.Body));
        Assert.Empty((await GetAsync<AssistantView>(stranger, Path)).Messages);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync($"{Path}/messages/2/rating", new RateAssistantRequest(true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.PutAsJsonAsync($"{Path}/messages/2/rating", new RateAssistantRequest(false))).StatusCode);

        var questions = await GetAsync<AssistantQuestionPage>(admin, $"{Desk}/questions?filter=NotHelpful");
        var question = Assert.Single(questions.Items);
        var conversation = await GetAsync<AssistantConversationView>(admin, $"{Desk}/conversations/{question.ConversationId}?locale=en");
        Assert.Equal((null, 2), (conversation.CustomerId, conversation.Messages.Count));
        var overview = await GetAsync<AssistantOverview>(admin, Desk);
        Assert.True(overview.Available);
        Assert.Equal(1, overview.NotHelpful);

        // Nobody else gets into the panel.
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync(Desk)).StatusCode);
        await factory.SignUpAsync(stranger, "asks@example.com", "correct horse 42");
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync($"{Desk}/conversations/{question.ConversationId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PutAsJsonAsync($"{Desk}/texts", new SaveAssistantTextsRequest([]))).StatusCode);

        // The day's limit of a guest; one count per day row, whatever the database.
        await AskAsync(guest, "سلام", "fa");
        await AskAsync(guest, "سلام", "fa");
        var refused = await guest.PostAsJsonAsync($"{Path}/messages", new AskAssistantRequest("سلام", "fa"));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains(AssistantErrors.Limit, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_guests_conversation_follows_into_the_account_and_leaves_with_it()
    {
        using var client = factory.CreateClient();
        await AskAsync(client, "Hello", "en");
        var user = (await factory.SignUpAsync(client, "keeps@example.com", "correct horse 42"))!;
        var view = await GetAsync<AssistantView>(client, $"{Path}?locale=en");
        Assert.True(view.SignedIn);
        Assert.Equal(2, view.Messages.Count);
        Assert.Contains("Hello", await client.GetStringAsync("/api/v1/account/personal-data"), StringComparison.Ordinal);
        Assert.Contains("no orders", (await AskAsync(client, "Where is my order?", "en")).Body, StringComparison.Ordinal);

        // Several first questions of a day at once: all are counted.
        var guests = Enumerable.Range(0, 4).Select(_ => factory.CreateClient()).ToList();
        await Task.WhenAll(guests.Select(g => AskAsync(g, "Hello", "en")));
        guests.ForEach(g => g.Dispose());
        using (var scope = factory.Services.CreateScope())
        {
            var days = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AssistantDays.AsNoTracking().ToListAsync();
            Assert.True(days.Sum(d => d.Questions) >= 6);
            Assert.Equal(days.Sum(d => d.Questions), days.Sum(d => d.Answers));
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"{Path}/end", null)).StatusCode);
        Assert.Empty((await GetAsync<AssistantView>(client, $"{Path}?locale=en")).Messages);
        (await client.PostAsJsonAsync("/api/v1/account/delete", new DeleteAccountRequest("correct horse 42"))).EnsureSuccessStatusCode();
        using var after = factory.Services.CreateScope();
        Assert.False(await after.ServiceProvider.GetRequiredService<AppDbContext>().AssistantConversations.IgnoreQueryFilters().AnyAsync(c => c.CustomerId == user.Id));
    }
}
