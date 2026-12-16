using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using OnlineShop.Application.Common;

namespace OnlineShop.Infrastructure.Notifications;

/// <summary>
/// <see cref="ISignedTokens"/> with Data Protection: one protector per purpose, the expiry signed with the value and
/// checked with <see cref="TimeProvider"/> (testable, unlike Data Protection's own time-limited protector).
/// </summary>
public sealed class DataProtectionSignedTokens(IDataProtectionProvider provider, TimeProvider clock) : ISignedTokens
{
    private const int MaxTokenLength = 1024;

    public string Create(string purpose, string value, DateTime? expiresUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        ArgumentNullException.ThrowIfNull(value);
        var expires = expiresUtc is { } at ? at.Ticks.ToString(CultureInfo.InvariantCulture) : "";
        return Protector(purpose).Protect($"{expires}|{value}");
    }

    public string? Read(string purpose, string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
            return null;
        string payload;
        try
        {
            payload = Protector(purpose).Unprotect(token.Trim());
        }
        catch (CryptographicException)
        {
            return null;
        }
        var bar = payload.IndexOf('|', StringComparison.Ordinal);
        if (bar < 0)
            return null;
        if (bar > 0
            && (!long.TryParse(payload.AsSpan(0, bar), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                || clock.GetUtcNow().UtcDateTime.Ticks > ticks))
            return null;
        return payload[(bar + 1)..];
    }

    private IDataProtector Protector(string purpose) => provider.CreateProtector("OnlineShop.SignedTokens.v1", purpose);
}
