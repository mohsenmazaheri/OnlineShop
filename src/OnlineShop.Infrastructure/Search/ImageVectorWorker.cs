using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OnlineShop.Application.Features;
using OnlineShop.Application.Search;

namespace OnlineShop.Infrastructure.Search;

/// <summary>
/// Every minute, while image search is on: makes the vectors of product images that have none yet
/// (<see cref="ImageVectorService"/>), a batch at a time and at most <see cref="MaxPerRun"/> per run, so a large catalogue
/// is worked through without holding the processor. Failures are logged and retried at the next tick.
/// </summary>
public sealed partial class ImageVectorWorker(IServiceScopeFactory scopes, IStoreFeatures features, TimeProvider clock, ILogger<ImageVectorWorker> logger)
    : BackgroundService
{
    internal static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    public const int Batch = 16;
    public const int MaxPerRun = 400;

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

    /// <summary>One pass; never throws. Returns how many images got a vector (or were found unreadable).</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!features.IsOn(Feature.ImageSearch))
            return 0;
        var total = 0;
        try
        {
            while (total < MaxPerRun)
            {
                using var scope = scopes.CreateScope();
                var handled = await scope.ServiceProvider.GetRequiredService<ImageVectorService>().IndexAsync(Batch, cancellationToken);
                if (handled == 0)
                    break;
                total += handled;
            }
            if (total > 0)
                LogIndexed(logger, total);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogError(logger, ex);
        }
        return total;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Made the image search vectors of {Count} product images.")]
    private static partial void LogIndexed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Making image search vectors failed.")]
    private static partial void LogError(ILogger logger, Exception exception);
}
