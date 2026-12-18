using System.Net.Http.Json;
using OnlineShop.Application.Accounts;
using OnlineShop.Infrastructure;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

/// <summary>Behind an HTTPS storefront the API marks the session cookie Secure, even though it is reached over plain HTTP internally.</summary>
public sealed class HttpsStorefrontTests(HttpsStorefrontTests.HttpsFactory factory) : IClassFixture<HttpsStorefrontTests.HttpsFactory>
{
    public sealed class HttpsFactory : ApiFactory
    {
        protected override IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>
        {
            ["Store:PublicUrl"] = "https://shop.example.com"
        };
    }

    [Fact]
    public async Task The_session_cookie_is_Secure_when_the_storefront_uses_HTTPS()
    {
        using var client = factory.CreateClient();

        var email = $"user-{Guid.NewGuid():N}@example.com";
        await factory.SignUpAsync(client, email, "correct horse 42", confirm: false);
        var (userId, token) = factory.Emails.LinkParametersFor(email);
        (await client.PostAsJsonAsync("/api/v1/account/confirm-email", new ConfirmEmailRequest(userId, token))).EnsureSuccessStatusCode();

        using var response = await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, "correct horse 42", false));

        response.EnsureSuccessStatusCode();
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(DependencyInjection.AuthCookieName + "=", StringComparison.Ordinal));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }
}
