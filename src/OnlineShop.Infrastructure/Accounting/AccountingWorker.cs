using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OnlineShop.Application.Accounting;

namespace OnlineShop.Infrastructure.Accounting;

/// <summary>
/// Every minute: books the shop's own accounting entries for what happened since the last run (sales, refunds,
/// deposits, stock), a batch at a time until nothing is left. Failures are logged and retried at the next tick.
/// </summary>
public sealed partial class AccountingWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<AccountingWorker> logger) : BackgroundService
{
    internal static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(20);
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>At most this many batches a tick, so a large backlog does not hold the job.</summary>
    internal const int MaxRounds = 10;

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
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var total = 0;
        try
        {
            for (var round = 0; round < MaxRounds; round++)
            {
                using var scope = scopes.CreateScope();
                var booked = await scope.ServiceProvider.GetRequiredService<AutomaticPostingService>().PostPendingAsync(cancellationToken);
                total += booked;
                if (booked == 0)
                    break;
            }
            if (total > 0)
                LogBooked(logger, total);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogError(logger, ex);
        }
        return total;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Booked {Count} automatic accounting entries.")]
    private static partial void LogBooked(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Booking the automatic accounting entries failed.")]
    private static partial void LogError(ILogger logger, Exception exception);
}
