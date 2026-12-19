using Microsoft.AspNetCore.Identity;

namespace OnlineShop.Infrastructure.Identity;

/// <summary>
/// A customer or staff account. Identified by email or mobile number (at least one, both unique);
/// <see cref="IdentityUser{TKey}.UserName"/> is an internal random value and never shown or used to sign in.
/// </summary>
public class AppUser : IdentityUser
{
    /// <summary>
    /// <see cref="IdentityUser{TKey}.LockoutEnd"/> of an account locked for good (suspended or erased). Not
    /// <see cref="DateTimeOffset.MaxValue"/>: its last fraction of a second rounds past the year 9999 in MySQL's datetime(6).
    /// </summary>
    public static readonly DateTimeOffset LockedForGood = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);

    public string? DisplayName { get; set; }

    /// <summary>Locale for emails and SMS (one of the store locales).</summary>
    public string? PreferredLocale { get; set; }

    public DateTime CreatedUtc { get; set; }

    /// <summary>Set when the customer deleted the account: the row stays (orders reference it) but holds no personal data.</summary>
    public DateTime? ErasedUtc { get; set; }

    /// <summary>Set while an administrator has suspended the account (it is also locked out, so no sign-in works).</summary>
    public DateTime? SuspendedUtc { get; set; }
}
