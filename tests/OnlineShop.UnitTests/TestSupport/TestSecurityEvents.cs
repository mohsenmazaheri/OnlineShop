using Microsoft.Extensions.Logging.Abstractions;
using OnlineShop.Application.Accounts;

namespace OnlineShop.UnitTests.TestSupport;

internal static class TestSecurityEvents
{
    /// <summary>Security events that go nowhere (tests that do not look at them).</summary>
    public static SecurityEvents None { get; } = new(NullLogger<SecurityEvents>.Instance);
}
