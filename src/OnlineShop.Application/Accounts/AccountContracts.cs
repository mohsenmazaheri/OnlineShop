namespace OnlineShop.Application.Accounts;

/// <summary>Password sign-up is by email; phone accounts are created by signing in with an SMS code (always verified).</summary>
public sealed record RegisterRequest(string? Email, string Password, string? DisplayName, string? Locale);

public sealed record SendPhoneCodeRequest(string Phone, string? Locale);

public sealed record PhoneSignInRequest(string Phone, string Code, string? DisplayName, string? Locale, bool RememberMe);

public sealed record ConfirmPhoneRequest(string Phone, string Code);

public sealed record PhoneSignInResult(CurrentUser User, bool IsNewAccount);

public sealed record LoginRequest(string Identifier, string Password, bool RememberMe);

public sealed record ConfirmEmailRequest(string UserId, string Token);

public sealed record ForgotPasswordRequest(string Email, string? Locale);

public sealed record ResetPasswordRequest(string UserId, string Token, string NewPassword);

/// <summary>The signed-in user as the storefront and admin panel see it.</summary>
public sealed record CurrentUser(
    string Id,
    string? DisplayName,
    string? Email,
    bool EmailConfirmed,
    string? PhoneNumber,
    bool PhoneNumberConfirmed,
    string? PreferredLocale,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    bool TwoFactorEnabled = false,
    bool HasPassword = false)
{
    public bool IsStaff => Permissions.Count > 0;
}

/// <summary>How a login identifier was interpreted.</summary>
public sealed record LoginIdentifier(string? Email, string? PhoneE164);

/// <summary>The outcome of a sign-in attempt; callers answer wrong credentials and unconfirmed emails alike.</summary>
public enum SignInStatus
{
    Succeeded,
    InvalidCredentials,
    LockedOut,
    TwoFactorRequired,
    NotAllowed,

    /// <summary>The password was right but the email is not confirmed yet (callers answer as for a wrong password).</summary>
    EmailNotConfirmed
}

/// <summary>Identity operations the application needs; implemented with ASP.NET Core Identity in Infrastructure.</summary>
public interface IAccountIdentity
{
    /// <summary>Whether an account already has this email (compared the way Identity normalizes it).</summary>
    Task<bool> EmailInUseAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Whether an account already has this phone number (E.164).</summary>
    Task<bool> PhoneInUseAsync(string phoneE164, CancellationToken cancellationToken = default);

    /// <summary>Creates a customer account. Returns the new user id, or the password/validation errors.</summary>
    Task<IdentityCreateResult> CreateCustomerAsync(
        string? email, string? phoneE164, string password, string? displayName, string? locale,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks the password and, on success, issues the auth cookie. Wrong identifier and wrong password look the same.
    /// Signing in with an email needs a confirmed email: the right password then gives EmailNotConfirmed (with the user id).
    /// </summary>
    Task<(SignInStatus Status, string? UserId)> PasswordSignInAsync(LoginIdentifier identifier, string password, bool rememberMe);

    /// <summary>Signs in a user who just proved who they are (e.g. right after registering).</summary>
    /// <returns>Succeeded, or TwoFactorRequired when the account has two-step sign-in on (the second step completes it).</returns>
    Task<SignInStatus> SignInAsync(string userId, bool rememberMe);

    Task SignOutAsync();

    /// <summary>The account as the app shows it; null when it does not exist.</summary>
    Task<CurrentUser?> FindAsync(string userId);

    /// <summary>Null when the user does not exist or has no email.</summary>
    Task<string?> CreateEmailConfirmationTokenAsync(string userId);

    /// <summary>False for an unknown user or an invalid or expired token.</summary>
    Task<bool> ConfirmEmailAsync(string userId, string token);

    /// <summary>Null when no account has this email (callers must not reveal that).</summary>
    Task<(string UserId, string Token, string? Locale)?> CreatePasswordResetTokenAsync(string email);

    /// <summary>Sets the new password; the link came by email, so the email counts as confirmed from then on.</summary>
    Task<IdentityCreateResult> ResetPasswordAsync(string userId, string token, string newPassword);

    Task<string?> FindUserIdByPhoneAsync(string phoneE164, CancellationToken cancellationToken = default);

    /// <summary>Creates a customer from a verified phone number (no password; signs in with SMS codes).</summary>
    Task<IdentityCreateResult> CreatePhoneCustomerAsync(string phoneE164, string? displayName, string? locale,
        CancellationToken cancellationToken = default);

    /// <summary>Locked out right now (too many wrong passwords, or a suspension).</summary>
    Task<bool> IsLockedOutAsync(string userId);

    /// <summary>Sets a verified phone number on an existing account (fails with DuplicatePhoneNumber when taken).</summary>
    Task<IdentityCreateResult> SetConfirmedPhoneAsync(string userId, string phoneE164);

    Task<string?> FindUserIdByEmailAsync(string email);

    Task<string?> FindUserIdByExternalLoginAsync(string provider, string providerKey);

    /// <summary>Creates a customer from an external login's email (no password; signs in with the provider).</summary>
    Task<IdentityCreateResult> CreateExternalCustomerAsync(string email, bool emailConfirmed, string? displayName, string? locale);

    /// <summary>Links a provider account; fails with LoginAlreadyAssociated when another account owns it.</summary>
    Task<IdentityCreateResult> AddExternalLoginAsync(string userId, string provider, string providerKey, string? displayName);

    /// <summary>The providers linked to the account ("Google").</summary>
    Task<IReadOnlyList<string>> GetExternalLoginsAsync(string userId);

    /// <summary>Unlinks a provider (the caller makes sure it is not the last way to sign in).</summary>
    Task<IdentityCreateResult> RemoveExternalLoginAsync(string userId, string provider);

    /// <summary>False for accounts made by SMS code or an external provider.</summary>
    Task<bool> HasPasswordAsync(string userId);
}

public sealed record IdentityCreateResult(string? UserId, IReadOnlyList<string> ErrorCodes)
{
    public bool Succeeded => ErrorCodes.Count == 0;

    public static IdentityCreateResult Success(string userId) => new(userId, []);

    public static IdentityCreateResult Failed(IReadOnlyList<string> errorCodes) => new(null, errorCodes);
}

/// <summary>Normalizes user-typed phone numbers to E.164 (+989121234567).</summary>
public interface IPhoneNumberNormalizer
{
    /// <returns>The E.164 form, or null when the input is not a valid phone number.</returns>
    string? Normalize(string input, string defaultRegion);
}
