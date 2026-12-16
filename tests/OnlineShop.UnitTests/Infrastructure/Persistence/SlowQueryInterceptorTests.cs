using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Infrastructure.Persistence.Interceptors;

namespace OnlineShop.UnitTests.Infrastructure.Persistence;

public sealed class SlowQueryInterceptorTests
{
    private sealed class ListLogger : ILogger<SlowQueryInterceptor>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static (SlowQueryInterceptor Interceptor, ListLogger Log) Create(int milliseconds)
    {
        var log = new ListLogger();
        return (new SlowQueryInterceptor(Options.Create(new SlowQueryOptions { SlowQueryMilliseconds = milliseconds }), log), log);
    }

    [Fact]
    public void Only_commands_over_the_limit_are_logged_with_their_sql()
    {
        var (interceptor, log) = Create(500);
        using var command = new SqliteCommand("SELECT name FROM products WHERE id = @id");

        interceptor.Check(command, TimeSpan.FromMilliseconds(499));
        interceptor.Check(command, TimeSpan.FromMilliseconds(500));
        Assert.Empty(log.Entries);

        command.Parameters.AddWithValue("@id", "secret-value");
        interceptor.Check(command, TimeSpan.FromMilliseconds(1234));
        var (level, message) = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Equal("Slow database command (1234 ms): SELECT name FROM products WHERE id = @id", message);
        Assert.DoesNotContain("secret-value", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_sql_is_cut_and_zero_turns_the_log_off()
    {
        var (interceptor, log) = Create(100);
        using var command = new SqliteCommand("SELECT " + new string('x', SlowQueryInterceptor.MaxSqlLength + 50));
        interceptor.Check(command, TimeSpan.FromSeconds(2));
        Assert.EndsWith(" …", Assert.Single(log.Entries).Message, StringComparison.Ordinal);

        var (off, quiet) = Create(0);
        off.Check(command, TimeSpan.FromMinutes(5));
        Assert.Empty(quiet.Entries);
    }

    private sealed class EmptyContext(DbContextOptions<EmptyContext> options) : DbContext(options);

    [Fact]
    public async Task Commands_run_through_it_unchanged()
    {
        var (interceptor, log) = Create(60_000);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new EmptyContext(new DbContextOptionsBuilder<EmptyContext>().UseSqlite(connection).AddInterceptors(interceptor).Options);

        Assert.Equal(0, await db.Database.ExecuteSqlRawAsync("CREATE TABLE t (v INTEGER)"));
        Assert.Equal(1, db.Database.ExecuteSqlRaw("INSERT INTO t VALUES (7)"));
        Assert.Equal([7], await db.Database.SqlQueryRaw<int>("SELECT v AS \"Value\" FROM t").ToListAsync());
        Assert.Equal([7], db.Database.SqlQueryRaw<int>("SELECT v AS \"Value\" FROM t").ToList());
        Assert.Empty(log.Entries);
    }
}
