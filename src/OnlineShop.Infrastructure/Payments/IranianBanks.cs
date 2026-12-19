using System.Globalization;
using System.Security.Cryptography;

namespace OnlineShop.Infrastructure.Payments;

/// <summary>What the Shaparak bank gateways (Mellat, Sadad) share: rial amounts, a numeric order id per attempt, Iran's time.</summary>
internal static class IranianBanks
{
    /// <summary>Iran's time (no daylight saving since 2022): the banks want local date and time.</summary>
    private static readonly TimeSpan IranOffset = TimeSpan.FromHours(3.5);

    public static bool Supports(string currency) => currency is "IRR" or "IRT";

    /// <summary>The amount in whole rials (a toman is ten rials); null when it is not whole.</summary>
    public static long? Rials(decimal amount, string currency)
    {
        var rials = currency == "IRT" ? amount * 10 : amount;
        return rials > 0 && decimal.Truncate(rials) == rials ? (long)rials : null;
    }

    /// <summary>
    /// The bank's numeric order id of an attempt (15 digits), the same every time for the same attempt, so it is
    /// not stored and the callback's order id can be checked against it.
    /// </summary>
    public static long OrderId(Guid paymentId)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(paymentId.ToByteArray(), hash);
        var value = BitConverter.ToUInt64(hash[..8]) % 900_000_000_000_000UL;
        return (long)value + 100_000_000_000_000L;
    }

    /// <summary>Now in Iran's time, for the local date and time fields the banks require.</summary>
    public static DateTimeOffset IranNow(TimeProvider clock) => clock.GetUtcNow().ToOffset(IranOffset);

    /// <summary>A number as the banks expect it in text fields (invariant digits, never the server culture's).</summary>
    public static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}
