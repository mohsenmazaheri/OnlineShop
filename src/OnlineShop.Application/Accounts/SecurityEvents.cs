using Microsoft.Extensions.Logging;

namespace OnlineShop.Application.Accounts;

/// <summary>
/// Security events worth an operator's attention (OWASP A09): failed and refused sign-ins, wrong second-step codes and
/// burned SMS codes, as warnings under one log category (this class) so they can be filtered and alerted on. They name
/// the account by its id only: never the email, phone, password or code that was typed. The request log line next to
/// each carries the address and time.
/// </summary>
public sealed partial class SecurityEvents(ILogger<SecurityEvents> logger)
{
    public void WrongPassword(string userId) => LogWrongPassword(logger, userId);

    public void LockedOut(string userId) => LogLockedOut(logger, userId);

    /// <summary>A password sign-in for an email or phone that has no account (the identifier itself is not logged).</summary>
    public void UnknownAccount() => LogUnknownAccount(logger);

    public void WrongSecondStep(string? userId, string method) => LogWrongSecondStep(logger, userId ?? "?", method);

    public void RecoveryCodeUsed(string userId) => LogRecoveryCodeUsed(logger, userId);

    public void PhoneCodeBurned(string? userId, string purpose) => LogPhoneCodeBurned(logger, userId ?? "-", purpose);

    [LoggerMessage(EventId = 4001, Level = LogLevel.Warning, Message = "Sign-in failed: wrong password for user {UserId}.")]
    private static partial void LogWrongPassword(ILogger logger, string userId);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Warning, Message = "Sign-in refused: user {UserId} is locked out.")]
    private static partial void LogLockedOut(ILogger logger, string userId);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Warning, Message = "Sign-in failed: no account has this email or phone.")]
    private static partial void LogUnknownAccount(ILogger logger);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Warning, Message = "Second sign-in step failed for user {UserId} ({Method}).")]
    private static partial void LogWrongSecondStep(ILogger logger, string userId, string method);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Warning, Message = "User {UserId} signed in with a recovery code.")]
    private static partial void LogRecoveryCodeUsed(ILogger logger, string userId);

    [LoggerMessage(EventId = 4006, Level = LogLevel.Warning, Message = "An SMS code for user {UserId} ({Purpose}) was burned after too many wrong attempts.")]
    private static partial void LogPhoneCodeBurned(ILogger logger, string userId, string purpose);
}
