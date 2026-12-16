namespace OnlineShop.Domain.Customers;

/// <summary>A product a signed-in customer saved for later. Personal data: erased with the account and exported.</summary>
public sealed class WishlistItem
{
    public required string CustomerId { get; set; }

    public Guid ProductId { get; set; }

    public DateTime AddedUtc { get; set; }

    /// <summary>The price the customer last saw or was told about (base currency); alerts compare against it.</summary>
    public decimal? SeenPrice { get; set; }

    /// <summary>Whether the product could be bought when last seen; "back in stock" fires when this was false.</summary>
    public bool SeenInStock { get; set; }
}
