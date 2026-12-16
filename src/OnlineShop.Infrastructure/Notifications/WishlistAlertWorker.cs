using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OnlineShop.Application.Messaging;

namespace OnlineShop.Infrastructure.Notifications;

/// <summary>
/// Every 15 minutes: sends the wishlist alerts that are due (<see cref="WishlistAlertService.RunAsync"/>). Failures are
/// logged and retried at the next tick.
/// </summary>
public sealed partial class WishlistAlertWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WishlistAlertWorker> logger) : BackgroundService
{
    internal static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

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

    /// <summary>One pass; never throws.</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var told = await scope.ServiceProvider.GetRequiredService<WishlistAlertService>().RunAsync(cancellationToken);
            if (told > 0)
                LogSent(logger, told);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogError(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent wishlist alerts to {Count} customers.")]
    private static partial void LogSent(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending wishlist alerts failed.")]
    private static partial void LogError(ILogger logger, Exception exception);
}
