using OnlineShop.Domain.Common;

namespace OnlineShop.Domain.Settings;

/// <summary>
/// A trust seal in the storefront's footer (eNamad, Samandehi): a link to the issuer's check page and the issuer's own
/// image, which must load from its server for the seal to count. Only known issuers' hosts are allowed.
/// </summary>
public sealed class TrustBadge : BaseEntity
{
    public const int MaxCount = 6;
    public const int NameMaxLength = 100;
    public const int UrlMaxLength = 500;

    public required string Name { get; set; }

    public required string LinkUrl { get; set; }

    public required string ImageUrl { get; set; }

    public int SortOrder { get; set; }
}
