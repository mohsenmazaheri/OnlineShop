using Microsoft.Extensions.Logging;
using OnlineShop.Application.Accounts;

namespace OnlineShop.UnitTests.Application;

public sealed class SecurityEventsTests
{
    internal sealed class ListLogger : ILogger<SecurityEvents>
    {
        public List<(LogLevel Level, int Id, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, eventId.Id, formatter(state, exception)));
    }

    [Fact]
    public void Every_event_is_a_warning_with_its_own_id_naming_the_account_by_id_only()
    {
        var logger = new ListLogger();
        var events = new SecurityEvents(logger);

        events.WrongPassword("u1");
        events.LockedOut("u1");
        events.UnknownAccount();
        events.WrongSecondStep(null, "authenticator");
        events.RecoveryCodeUsed("u2");
        events.PhoneCodeBurned(null, "SignIn");

        Assert.All(logger.Entries, e => Assert.Equal(LogLevel.Warning, e.Level));
        Assert.Equal([4001, 4002, 4003, 4004, 4005, 4006], logger.Entries.Select(e => e.Id));
        Assert.Equal("Sign-in failed: wrong password for user u1.", logger.Entries[0].Message);
        Assert.Equal("Second sign-in step failed for user ? (authenticator).", logger.Entries[3].Message);
        Assert.Equal("An SMS code for user - (SignIn) was burned after too many wrong attempts.", logger.Entries[5].Message);
    }
}
