namespace OnlineShop.Domain.Analytics;

/// <summary>
/// The shop's own visit statistics: views and visits of one page (or arrivals from one referring site) on one shop day.
/// Counters only: no visitor, address, cookie or browser is stored, so they need no consent and hold no personal data.
/// </summary>
public sealed class VisitCount
{
    public const int TargetMaxLength = 200;

    public DateOnly Day { get; set; }

    /// <summary><see cref="VisitKinds"/>: a page of the storefront or a referring site.</summary>
    public required string Kind { get; set; }

    /// <summary>The page path without language and query (products as "p/{number}"), or the referring host.</summary>
    public required string Target { get; set; }

    public long Views { get; set; }

    /// <summary>Views that started a visit (arrived from outside the shop or directly).</summary>
    public long Visits { get; set; }
}

/// <summary>The values of <see cref="VisitCount.Kind"/>.</summary>
public static class VisitKinds
{
    public const string Page = "page";
    public const string Referrer = "ref";
}
