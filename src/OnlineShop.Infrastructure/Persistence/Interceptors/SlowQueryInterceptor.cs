using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OnlineShop.Infrastructure.Persistence.Interceptors;

/// <summary>Slow query logging (section <c>Database</c>, next to <see cref="DatabaseOptions"/>).</summary>
public sealed class SlowQueryOptions
{
    /// <summary>Database commands that take longer are logged as warnings with their SQL; 0 turns the log off.</summary>
    [Range(0, 600_000)]
    public int SlowQueryMilliseconds { get; set; } = 500;
}

/// <summary>
/// Logs every database command slower than <see cref="SlowQueryOptions.SlowQueryMilliseconds"/>: how long it took
/// and its SQL text (parameter values are never logged, so no personal data reaches the log). Shows operators which
/// queries need an index or a rewrite.
/// </summary>
public sealed partial class SlowQueryInterceptor(IOptions<SlowQueryOptions> options, ILogger<SlowQueryInterceptor> logger)
    : DbCommandInterceptor
{
    internal const int MaxSqlLength = 4000;

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        Check(command, eventData.Duration);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        Check(command, eventData.Duration);
        return ValueTask.FromResult(result);
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Check(command, eventData.Duration);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Check(command, eventData.Duration);
        return ValueTask.FromResult(result);
    }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        Check(command, eventData.Duration);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    {
        Check(command, eventData.Duration);
        return ValueTask.FromResult(result);
    }

    /// <summary>Logs the command when it took longer than the configured limit.</summary>
    internal void Check(DbCommand command, TimeSpan duration)
    {
        var limit = options.Value.SlowQueryMilliseconds;
        if (limit <= 0 || duration.TotalMilliseconds <= limit)
            return;
        var sql = command.CommandText;
        LogSlow(logger, (long)duration.TotalMilliseconds, sql.Length > MaxSqlLength ? sql[..MaxSqlLength] + " …" : sql);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Slow database command ({Milliseconds} ms): {Sql}")]
    private static partial void LogSlow(ILogger logger, long milliseconds, string sql);
}
