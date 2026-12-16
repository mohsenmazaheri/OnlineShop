namespace OnlineShop.Domain.Analytics;

/// <summary>
/// Where an order's buyer came from, decided from the campaign (utm_*) or the referring site of a visit:
/// <see cref="Unknown"/> when the browser kept nothing (no consent, or an order from before 10f).
/// </summary>
public enum TrafficChannel
{
    Unknown,
    Direct,
    Organic,
    Paid,
    Social,
    Email,
    Referral,
    Campaign,
}
