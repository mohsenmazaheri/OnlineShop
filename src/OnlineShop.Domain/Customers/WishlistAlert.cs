namespace OnlineShop.Domain.Customers;

/// <summary>
/// A customer's wish to hear by email (and push) when a wishlist product is back in stock or cheaper. Present = on.
/// Personal data: erased with the account and exported.
/// </summary>
public sealed class WishlistAlert
{
    public required string CustomerId { get; set; }

    /// <summary>The language of the messages.</summary>
    public string Locale { get; set; } = string.Empty;

    public DateTime CreatedUtc { get; set; }

    /// <summary>When the last alert went out (at most one a day).</summary>
    public DateTime? LastSentUtc { get; set; }
}
