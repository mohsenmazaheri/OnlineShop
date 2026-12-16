namespace OnlineShop.Application.Common;

/// <summary>
/// Tokens for links in emails (confirm a subscription, stop alerts) that carry a value signed with the shop's keys, so
/// nothing is stored and a token for one purpose never works for another. Implemented with Data Protection.
/// </summary>
public interface ISignedTokens
{
    /// <param name="purpose">What the token allows ("newsletter-confirm"); part of the signature.</param>
    /// <param name="expiresUtc">After this the token is refused; null = valid while the keys exist.</param>
    string Create(string purpose, string value, DateTime? expiresUtc = null);

    /// <summary>The signed value, or null when the token is not one of ours, for another purpose, or expired.</summary>
    string? Read(string purpose, string? token);
}
