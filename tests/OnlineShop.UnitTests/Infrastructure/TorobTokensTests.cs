using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OnlineShop.Infrastructure.Feeds;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class TorobTokensTests
{
    private static readonly string[] Audiences = ["x.test", "shop.test"];
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Ed25519PrivateKeyParameters _key;
    private readonly string _publicKey;

    public TorobTokensTests()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        _key = (Ed25519PrivateKeyParameters)pair.Private;
        _publicKey = Convert.ToBase64String(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetDerEncoded());
    }

    private TorobTokens Tokens(string? key = null) =>
        new(Options.Create(new TorobFeedOptions { PublicKey = key ?? _publicKey }), _clock);

    private string Token(object claims, string alg = "EdDSA", Ed25519PrivateKeyParameters? key = null)
    {
        static string Part(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var head = Part(JsonSerializer.SerializeToUtf8Bytes(new { alg, typ = "JWT", v = 1 }));
        var body = Part(JsonSerializer.SerializeToUtf8Bytes(claims));
        var signer = new Ed25519Signer();
        signer.Init(true, key ?? _key);
        var data = Encoding.ASCII.GetBytes($"{head}.{body}");
        signer.BlockUpdate(data, 0, data.Length);
        return $"{head}.{body}.{Part(signer.GenerateSignature())}";
    }

    private static object Claims(string aud = "shop.test", int expIn = 60, int nbfAgo = 10) =>
        new { aud, exp = Now.AddSeconds(expIn).ToUnixTimeSeconds(), nbf = Now.AddSeconds(-nbfAgo).ToUnixTimeSeconds() };

    [Fact]
    public void A_token_signed_by_Torob_for_this_shop_and_valid_now_passes()
    {
        var tokens = Tokens();
        Assert.True(tokens.IsValid(Token(Claims()), "1", "shop.test"));
        Assert.True(tokens.IsValid(Token(Claims()), null, "SHOP.test"));
        Assert.True(tokens.IsValid(Token(new { aud = Audiences, exp = Now.AddMinutes(1).ToUnixTimeSeconds() }), "1", "shop.test"));
        // With PEM lines around the key, as Torob's guide shows it.
        Assert.True(Tokens($"-----BEGIN PUBLIC KEY-----\n{_publicKey}\n-----END PUBLIC KEY-----").IsValid(Token(Claims()), "1", "shop.test"));
    }

    [Fact]
    public void Other_hosts_times_keys_versions_and_shapes_fail()
    {
        var tokens = Tokens();
        Assert.False(tokens.IsValid(Token(Claims(aud: "other.test")), "1", "shop.test"));
        Assert.False(tokens.IsValid(Token(Claims(aud: "shop.test:8080")), "1", "shop.test"));
        Assert.False(tokens.IsValid(Token(Claims(expIn: -120)), "1", "shop.test"));
        Assert.False(tokens.IsValid(Token(Claims(nbfAgo: -120)), "1", "shop.test"));
        Assert.False(tokens.IsValid(Token(new { aud = "shop.test" }), "1", "shop.test"));
        Assert.False(tokens.IsValid(Token(Claims()), "2", "shop.test"));
        Assert.False(tokens.IsValid(Token(Claims(), alg: "none"), "1", "shop.test"));
        var stranger = (Ed25519PrivateKeyParameters)new Ed25519KeyPairGenerator().Also(g => g.Init(new Ed25519KeyGenerationParameters(new SecureRandom()))).GenerateKeyPair().Private;
        Assert.False(tokens.IsValid(Token(Claims(), key: stranger), "1", "shop.test"));
        Assert.False(tokens.IsValid(Token(Claims())[..^4] + "AAAA", "1", "shop.test"));
        Assert.False(tokens.IsValid("a.b", "1", "shop.test"));
        Assert.False(tokens.IsValid("!!.??.**", "1", "shop.test"));
        Assert.False(tokens.IsValid(null, "1", "shop.test"));
        // A small clock difference is tolerated.
        Assert.True(tokens.IsValid(Token(Claims(expIn: -30)), "1", "shop.test"));
    }

    [Fact]
    public void Torobs_published_key_is_the_default_and_loads()
    {
        Assert.Equal(TorobFeedOptions.TorobPublicKey, new TorobFeedOptions().PublicKey);
        Assert.False(Tokens(TorobFeedOptions.TorobPublicKey).IsValid(Token(Claims()), "1", "shop.test"));
    }
}

internal static class GeneratorExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
