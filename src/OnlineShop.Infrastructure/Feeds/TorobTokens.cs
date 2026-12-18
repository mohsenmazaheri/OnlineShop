using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Feeds;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace OnlineShop.Infrastructure.Feeds;

/// <summary>Torob's feed calls (section <c>Feeds:Torob</c>).</summary>
public sealed class TorobFeedOptions
{
    public const string SectionName = "Feeds:Torob";

    /// <summary>Torob's Ed25519 public key (base64 SPKI) from its token guide (github.com/torob/Torob-Sync).</summary>
    public const string TorobPublicKey = "MCowBQYDK2VwAyEAt6Mu4T0pBORY11W+QeM35UsmLO3vsf+6yKpFDEImFk0=";

    /// <summary>The key Torob's tokens are checked with; change it only if Torob publishes a new one.</summary>
    [Required(ErrorMessage = "Feeds:Torob:PublicKey must be Torob's public key.")]
    public string PublicKey { get; set; } = TorobPublicKey;

    /// <summary>Clock difference tolerated for exp/nbf.</summary>
    [Range(0, 300)]
    public int ClockSkewSeconds { get; set; } = 60;
}

/// <summary>
/// Checks Torob's call token (torob_api_token_guide.md): a JWT signed with EdDSA (Ed25519) by Torob's key, valid now
/// (exp, nbf) and addressed to this shop (aud = the host Torob called, with its port when it has one). .NET has no
/// Ed25519 of its own, so the signature is checked with BouncyCastle (already used by MailKit).
/// </summary>
public sealed class TorobTokens(IOptions<TorobFeedOptions> options, TimeProvider clock) : ITorobTokens
{
    public const string SupportedVersion = "1";

    private readonly Lazy<Ed25519PublicKeyParameters> _key = new(() =>
        (Ed25519PublicKeyParameters)PublicKeyFactory.CreateKey(Convert.FromBase64String(Pem(options.Value.PublicKey))));

    /// <summary>
    /// True only for a token in the supported version, signed by Torob's key, valid now and addressed to
    /// <paramref name="audience"/>; any malformed token is simply invalid.
    /// </summary>
    public bool IsValid(string? token, string? version, string audience)
    {
        if (string.IsNullOrEmpty(token) || (version is not null && version != SupportedVersion))
            return false;
        var parts = token.Split('.');
        if (parts.Length != 3)
            return false;
        try
        {
            using var header = JsonDocument.Parse(Base64Url(parts[0]));
            if (!header.RootElement.TryGetProperty("alg", out var alg) || alg.GetString() != "EdDSA")
                return false;

            var signer = new Ed25519Signer();
            signer.Init(false, _key.Value);
            var signed = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
            signer.BlockUpdate(signed, 0, signed.Length);
            if (!signer.VerifySignature(Base64Url(parts[2])))
                return false;

            using var payload = JsonDocument.Parse(Base64Url(parts[1]));
            var claims = payload.RootElement;
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            var skew = options.Value.ClockSkewSeconds;
            if (!claims.TryGetProperty("exp", out var exp) || !exp.TryGetInt64(out var expires) || now > expires + skew)
                return false;
            if (claims.TryGetProperty("nbf", out var nbf) && (!nbf.TryGetInt64(out var notBefore) || now < notBefore - skew))
                return false;
            return claims.TryGetProperty("aud", out var aud) && Audiences(aud).Any(a => string.Equals(a, audience, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Audiences(JsonElement aud) => aud.ValueKind switch
    {
        JsonValueKind.String => [aud.GetString()!],
        JsonValueKind.Array => aud.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String).Select(a => a.GetString()!),
        _ => [],
    };

    /// <summary>The key as base64 DER, with or without the PEM lines around it.</summary>
    private static string Pem(string key) =>
        string.Concat(key.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal)));

    private static byte[] Base64Url(string value)
    {
        var text = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(text.PadRight(text.Length + ((4 - (text.Length % 4)) % 4), '='));
    }
}
