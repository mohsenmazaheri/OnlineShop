namespace OnlineShop.Domain.Analytics;

/// <summary>
/// An address of the shop that answered "not found", with how often and from where (the shop's own page, or only the
/// host of another site) it was last reached, so staff can fix the link or add a redirect. No visitor data.
/// </summary>
public sealed class NotFoundHit
{
    public const int PathMaxLength = 300;

    public required string Path { get; set; }

    public long Hits { get; set; }

    public DateTime FirstSeenUtc { get; set; }

    public DateTime LastSeenUtc { get; set; }

    /// <summary>The shop page that linked here, or the other site's host; null when it was typed or bookmarked.</summary>
    public string? LastReferrer { get; set; }
}
