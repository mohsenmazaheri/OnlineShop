using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OnlineShop.Api.Common;
using OnlineShop.Application.Assistant;
using OnlineShop.Infrastructure.Assistant;
using OnlineShop.UnitTests.Application;

namespace OnlineShop.UnitTests.Api;

public sealed class AssistantStreamResultTests : AssistantTestBase
{
    private readonly MemoryStream _body = new();

    private string Written => Encoding.UTF8.GetString(_body.ToArray());

    private DefaultHttpContext Http() => new()
    {
        Response = { Body = _body },
        RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider()
    };

    private async Task StreamAsync(HttpContext http, Func<Task>? meanwhile = null)
    {
        await SeedShopAsync();
        await using var db = Database.CreateContext();
        var service = Service(db);
        var ask = (await service.AskAsync(new AssistantVisitor(null, null), new AskAssistantRequest("Hello?", "en"))).Value;
        var running = new AssistantStreamResult(ask, service, Database.Clock, CancellationToken.None).ExecuteAsync(http);
        if (meanwhile is not null)
            await meanwhile();
        await running;
    }

    [Fact]
    public async Task It_sends_sentences_then_the_finished_message_and_keeps_a_quiet_stream_open()
    {
        var may = new TaskCompletionSource();
        Limits.TimeoutSeconds = 600;
        Agent.Play = async (_, _) =>
        {
            await may.Task;
            return "We are glad to help. Ask us anything.";
        };
        var http = Http();
        await StreamAsync(http, async () =>
        {
            for (var i = 0; i < 50 && !Written.Contains(": still here", StringComparison.Ordinal); i++)
            {
                Database.Clock.Advance(AssistantStreamResult.Heartbeat);
                await Task.Delay(10);
            }
            may.SetResult();
        });
        Assert.Equal("text/event-stream", http.Response.ContentType);
        Assert.Contains("no-transform", http.Response.Headers.CacheControl.ToString(), StringComparison.Ordinal);
        Assert.Equal("no", http.Response.Headers["X-Accel-Buffering"]);
        Assert.Contains(": still here", Written, StringComparison.Ordinal);
        var events = Written.Split("\n\n").Where(e => e.StartsWith("data: ", StringComparison.Ordinal)).ToList();
        Assert.Contains("\"text\"", events[0], StringComparison.Ordinal);
        Assert.Contains("\"done\"", events[^1], StringComparison.Ordinal);
        Assert.Contains("Ask us anything.", events[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_is_a_code_and_never_the_reason()
    {
        Agent.Play = (_, _) => throw new AssistantUnavailableException("secret-host is down");
        await StreamAsync(Http());
        Assert.Contains(AssistantErrors.Failed, Written, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-host", Written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_answer_is_kept_when_the_visitor_left()
    {
        var http = Http();
        http.RequestAborted = new CancellationToken(canceled: true);
        await StreamAsync(http);
        Assert.Empty(Written);
        await using var db = Database.CreateContext();
        Assert.Equal("Hello!", Assert.Single(db.AssistantMessages.Where(m => !m.FromCustomer).ToList()).Body);
    }

    [Fact]
    public async Task The_cleaning_job_survives_a_failure()
    {
        // Nothing is registered: resolving the service throws, and the job only logs it.
        await using var empty = new ServiceCollection().BuildServiceProvider();
        using var worker = new AssistantMaintenanceWorker(empty.GetRequiredService<IServiceScopeFactory>(), Database.Clock, NullLogger<AssistantMaintenanceWorker>.Instance);
        await worker.RunOnceAsync(CancellationToken.None);
    }
}
