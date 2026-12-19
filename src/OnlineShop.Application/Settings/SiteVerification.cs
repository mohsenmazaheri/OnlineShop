using System.Text.RegularExpressions;
using FluentValidation;

namespace OnlineShop.Application.Settings;

/// <summary>
/// Site ownership codes for Google Search Console and Bing Webmaster Tools: every storefront page carries them as meta
/// tags (<c>google-site-verification</c>, <c>msvalidate.01</c>), which the services' verifiers read in &lt;head&gt;. Public
/// values, not secrets.
/// </summary>
public sealed record SiteVerification(string? Google, string? Bing)
{
    public static SiteVerification None { get; } = new(null, null);
}

/// <summary>Error codes of the site verification codes (translated by the web app under <c>admin.settingsErrors</c>).</summary>
public static class SiteVerificationErrors
{
    public const string GoogleInvalid = "settings.verification_google_invalid";
    public const string BingInvalid = "settings.verification_bing_invalid";
}

/// <summary>What a Search Console or Bing verification code may look like, and how a pasted one is cleaned.</summary>
public static partial class SiteVerificationRules
{
    public const int MaxLength = 100;

    /// <summary>A code as the services issue them: letters, digits, "-" and "_".</summary>
    public static bool IsCode(string? code) => code is null || Code().IsMatch(code);

    /// <summary>
    /// Trimmed, empty as null; a whole pasted meta tag (<c>&lt;meta name="…" content="CODE" /&gt;</c>) becomes its code.
    /// </summary>
    public static SiteVerification Normalize(SiteVerification codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        return new SiteVerification(Clean(codes.Google), Clean(codes.Bing));
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var text = value.Trim();
        return Content().Match(text) is { Success: true } tag ? tag.Groups[1].Value.Trim() : text;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{8,100}$")]
    private static partial Regex Code();

    [GeneratedRegex("""^<meta\b[^>]*\bcontent\s*=\s*["']([^"']*)["'][^>]*>$""", RegexOptions.IgnoreCase)]
    private static partial Regex Content();
}

/// <summary>Checks the normalized codes (see <see cref="SiteVerificationRules.Normalize"/>).</summary>
public sealed class SiteVerificationValidator : AbstractValidator<SiteVerification>
{
    public SiteVerificationValidator()
    {
        RuleFor(v => v.Google).Must(code => SiteVerificationRules.IsCode(SiteVerificationRules.Normalize(new SiteVerification(code, null)).Google))
            .WithErrorCode(SiteVerificationErrors.GoogleInvalid);
        RuleFor(v => v.Bing).Must(code => SiteVerificationRules.IsCode(SiteVerificationRules.Normalize(new SiteVerification(null, code)).Bing))
            .WithErrorCode(SiteVerificationErrors.BingInvalid);
    }
}
