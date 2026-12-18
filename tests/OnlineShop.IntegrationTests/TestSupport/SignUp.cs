using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OnlineShop.Application.Accounts;

namespace OnlineShop.IntegrationTests.TestSupport;

/// <summary>
/// A customer signing up the way the storefront does: sign-up (202, the same answer for every address), the link in
/// the confirmation email, then a password sign-in that leaves the session cookie on <c>client</c>.
/// </summary>
public static class SignUp
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Signs up and, unless <paramref name="confirm"/> is false, confirms the email and signs in.</summary>
    public static async Task<CurrentUser?> SignUpAsync(this ApiFactory factory, HttpClient client, string email, string password,
        string? locale = "en", string? displayName = null, bool confirm = true)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(client);
        using var registered = await client.PostAsJsonAsync("/api/v1/account/register", new RegisterRequest(email, password, displayName, locale));
        if (registered.StatusCode != HttpStatusCode.Accepted)
            throw new InvalidOperationException($"Sign-up answered {(int)registered.StatusCode}: {await registered.Content.ReadAsStringAsync()}");
        if (!confirm)
            return null;

        var (userId, token) = factory.Emails.LinkParametersFor(email);
        (await client.PostAsJsonAsync("/api/v1/account/confirm-email", new ConfirmEmailRequest(userId, token))).EnsureSuccessStatusCode();
        using var signedIn = await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, password, false));
        signedIn.EnsureSuccessStatusCode();
        return await signedIn.Content.ReadFromJsonAsync<CurrentUser>(Json);
    }
}
