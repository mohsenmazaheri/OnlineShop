using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OnlineShop.Application.Settings;

namespace OnlineShop.Infrastructure.Settings;

/// <summary>
/// Every minute: reads the store settings row again, so a change saved by another instance (or directly in the
/// database) takes effect without a restart. The API loads it once at start-up too. Failures are logged and retried.
/// </summary>
public sealed partial class StoreSettingsWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<StoreSettingsWorker> logger) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval, clock);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>One reload; never throws (the settings in memory stay as they were).</summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<StoreSettingsService>().LoadAsync(cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogError(logger, ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Reading the store settings failed; the previous values stay in effect.")]
    private static partial void LogError(ILogger logger, Exception exception);
}
