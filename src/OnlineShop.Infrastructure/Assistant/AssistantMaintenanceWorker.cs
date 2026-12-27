using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OnlineShop.Application.Assistant;

namespace OnlineShop.Infrastructure.Assistant;

/// <summary>Every hour: conversations with the assistant whose time is up are deleted (<see cref="AssistantMaintenanceService"/>).</summary>
public sealed partial class AssistantMaintenanceWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AssistantMaintenanceWorker> logger) : BackgroundService
{
    internal static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(70);
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartDelay, clock, stoppingToken);
            using var timer = new PeriodicTimer(Interval, clock);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>One pass; never throws (a failure must not stop the job or the app).</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AssistantMaintenanceService>().RunAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogError(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Deleting old conversations with the assistant failed.")]
    private static partial void LogError(ILogger logger, Exception exception);
}
