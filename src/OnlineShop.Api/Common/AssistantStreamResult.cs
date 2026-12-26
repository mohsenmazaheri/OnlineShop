using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Assistant;

namespace OnlineShop.Api.Common;

/// <summary>
/// What the stream tells the browser: <c>text</c> (sentences as they come), <c>restart</c> (forget the text so far),
/// <c>done</c> with the finished message (it replaces the text) or <c>error</c> with its code.
/// </summary>
public sealed record AssistantEvent(string Type, string? Text = null, AssistantMessageView? Message = null, string? Code = null);

/// <summary>
/// The assistant's answer as server-sent events. It is written to its end and kept even when the visitor leaves the page
/// meanwhile; a comment every few seconds keeps the proxies in between from closing the connection while the model reads.
/// </summary>
public sealed class AssistantStreamResult(AssistantAsk ask, AssistantService assistant, TimeProvider clock, CancellationToken stopping) : IResult
{
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(10);

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var response = httpContext.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache, no-store, no-transform";
        response.Headers["X-Accel-Buffering"] = "no";
        var json = httpContext.RequestServices.GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions;
        using var writing = new SemaphoreSlim(1, 1);

        async Task SendAsync(string text)
        {
            if (httpContext.RequestAborted.IsCancellationRequested)
                return;
            await writing.WaitAsync(CancellationToken.None);
            try
            {
                await response.WriteAsync(text, httpContext.RequestAborted);
                await response.Body.FlushAsync(httpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
                // The visitor left; the answer goes on without them.
            }
            finally
            {
                writing.Release();
            }
        }

        Task TellAsync(AssistantEvent news) => SendAsync($"data: {JsonSerializer.Serialize(news, json)}\n\n");

        await SendAsync(": reading\n\n");
        using var beats = new CancellationTokenSource();
        var beating = BeatAsync(() => SendAsync(": still here\n\n"), beats.Token);
        try
        {
            var answer = await assistant.AnswerAsync(ask, (text, _) => TellAsync(text is null ? new AssistantEvent("restart") : new AssistantEvent("text", text)), stopping);
            await TellAsync(answer.IsSuccess ? new AssistantEvent("done", Message: answer.Value) : new AssistantEvent("error", Code: answer.Error!.Code));
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The shop is stopping.
        }
        finally
        {
            await beats.CancelAsync();
            await beating;
        }
    }

    private async Task BeatAsync(Func<Task> beat, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Heartbeat, clock, cancellationToken);
                await beat();
            }
        }
        catch (OperationCanceledException)
        {
            // The answer is there.
        }
    }
}
