using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Authorization;
using OnlineShop.Infrastructure;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests;

public sealed class AccountTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Password = "correct horse 42";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    [Fact]
    public async Task Sign_up_answers_without_a_session_and_after_the_email_link_signs_in_with_an_HttpOnly_cookie()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();

        using var register = await client.PostAsJsonAsync("/api/v1/account/register", new RegisterRequest(email, Password, "Ali", "en"));

        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);
        Assert.False(register.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account/me")).StatusCode);

        var (userId, token) = factory.Emails.LinkParametersFor(email);
        (await client.PostAsJsonAsync("/api/v1/account/confirm-email", new ConfirmEmailRequest(userId, token))).EnsureSuccessStatusCode();
        using var login = await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, Password, false));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith(DependencyInjection.AuthCookieName + "=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);

        var me = await client.GetFromJsonAsync<CurrentUser>("/api/v1/account/me", Json);
        Assert.Equal(email, me!.Email);
        Assert.Equal("Ali", me.DisplayName);
        Assert.True(me.EmailConfirmed);
        Assert.Equal([AppRoles.Customer], me.Roles);
        Assert.Empty(me.Permissions);
    }

    [Fact]
    public async Task Me_requires_a_session_and_logout_ends_it()
    {
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account/me")).StatusCode);

        await RegisterAsync(client, NewEmail());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/account/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/account/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account/me")).StatusCode);
    }

    [Fact]
    public async Task Until_the_email_is_confirmed_the_right_password_answers_like_a_wrong_one_and_resends_the_link()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await factory.SignUpAsync(client, email, Password, confirm: false);
        Assert.Contains(ApiFactory.PublicUrl + "/en/account/confirm-email?", factory.Emails.Sent.Last(m => m.To == email).TextBody, StringComparison.Ordinal);
        var sent = factory.Emails.Sent.Count(m => m.To == email);

        await AssertProblemAsync(await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, "wrong password 1", false)),
            HttpStatusCode.BadRequest, AccountErrors.InvalidCredentials);
        Assert.Equal(sent, factory.Emails.Sent.Count(m => m.To == email));
        await AssertProblemAsync(await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, Password, false)),
            HttpStatusCode.BadRequest, AccountErrors.InvalidCredentials);
        Assert.Equal(sent + 1, factory.Emails.Sent.Count(m => m.To == email));

        var (userId, token) = factory.Emails.LinkParametersFor(email);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/account/confirm-email", new ConfirmEmailRequest(userId, token))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, Password, false))).StatusCode);
        Assert.True((await client.GetFromJsonAsync<CurrentUser>("/api/v1/account/me", Json))!.EmailConfirmed);
    }

    [Fact]
    public async Task A_password_reset_link_also_confirms_the_email()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await factory.SignUpAsync(client, email, Password, confirm: false);

        (await client.PostAsJsonAsync("/api/v1/account/forgot-password", new ForgotPasswordRequest(email, "en"))).EnsureSuccessStatusCode();
        var (userId, token) = factory.Emails.LinkParametersFor(email);
        const string newPassword = "a brand new passphrase 9";
        (await client.PostAsJsonAsync("/api/v1/account/reset-password", new ResetPasswordRequest(userId, token, newPassword))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, newPassword, false))).StatusCode);
        Assert.True((await client.GetFromJsonAsync<CurrentUser>("/api/v1/account/me", Json))!.EmailConfirmed);
    }

    [Fact]
    public async Task A_forged_confirmation_token_is_rejected()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await factory.SignUpAsync(client, email, Password, confirm: false);
        var (userId, _) = factory.Emails.LinkParametersFor(email);

        using var response = await client.PostAsJsonAsync("/api/v1/account/confirm-email", new ConfirmEmailRequest(userId, "forged"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, AccountErrors.InvalidToken);
    }

    [Fact]
    public async Task Signing_up_with_a_taken_email_answers_the_same_and_sends_its_owner_a_password_link()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);

        using var stranger = factory.CreateClient();
        using var again = await stranger.PostAsJsonAsync("/api/v1/account/register",
            new RegisterRequest(email.ToUpperInvariant(), "someone elses pass 5", null, null));

        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
        Assert.False(again.Headers.Contains("Set-Cookie"));
        var upper = email.ToUpperInvariant();
        var mail = factory.Emails.Sent.Last(m => m.To == upper);
        Assert.Contains(ApiFactory.PublicUrl + "/en/account/reset-password?", mail.TextBody, StringComparison.Ordinal);
        // The stranger's password does nothing; the owner's still works.
        await AssertProblemAsync(await stranger.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, "someone elses pass 5", false)),
            HttpStatusCode.BadRequest, AccountErrors.InvalidCredentials);
        Assert.Equal(HttpStatusCode.OK, (await stranger.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, Password, false))).StatusCode);
    }

    [Fact]
    public async Task An_eight_character_password_with_a_digit_is_accepted()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/account/register", new RegisterRequest(NewEmail(), "abcdefg1", null, null));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Weak_passwords_get_a_validation_problem_with_error_codes()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/account/register", new RegisterRequest(NewEmail(), "short1", null, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var codes = body.RootElement.GetProperty("errors").GetProperty("password").EnumerateArray().Select(e => e.GetString());
        Assert.Contains(AccountErrors.PasswordTooShort, codes);
    }

    [Fact]
    public async Task Sign_in_codes_are_unavailable_while_no_SMS_provider_is_configured()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/account/phone/send-code", new SendPhoneCodeRequest("09121234567", "fa"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, AccountErrors.SmsDisabled);
    }

    [Fact]
    public async Task Login_with_the_right_password_works_and_wrong_ones_all_look_the_same()
    {
        var email = NewEmail();
        await RegisterAsync(factory.CreateClient(), email);
        using var client = factory.CreateClient();

        await AssertProblemAsync(await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, "wrong password 1", false)),
            HttpStatusCode.BadRequest, AccountErrors.InvalidCredentials);
        await AssertProblemAsync(await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(NewEmail(), Password, false)),
            HttpStatusCode.BadRequest, AccountErrors.InvalidCredentials);

        using var ok = await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, Password, true));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(email, (await client.GetFromJsonAsync<CurrentUser>("/api/v1/account/me", Json))!.Email);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_for_the_right_password()
    {
        var email = NewEmail();
        await RegisterAsync(factory.CreateClient(), email);
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
            await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, $"wrong password {i}", false));

        using var locked = await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, Password, false));
        await AssertProblemAsync(locked, HttpStatusCode.Forbidden, AccountErrors.LockedOut);
    }

    [Fact]
    public async Task Password_reset_by_email_replaces_the_password()
    {
        var email = NewEmail();
        await RegisterAsync(factory.CreateClient(), email);
        using var client = factory.CreateClient();

        using var forgot = await client.PostAsJsonAsync("/api/v1/account/forgot-password", new ForgotPasswordRequest(email, "fa"));
        Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        Assert.Contains(ApiFactory.PublicUrl + "/en/account/reset-password?", factory.Emails.Sent.Last(m => m.To == email).TextBody, StringComparison.Ordinal);
        var (userId, token) = factory.Emails.LinkParametersFor(email);

        const string newPassword = "a brand new passphrase 9";
        using var reset = await client.PostAsJsonAsync("/api/v1/account/reset-password", new ResetPasswordRequest(userId, token, newPassword));
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, Password, false))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/account/login", new LoginRequest(email, newPassword, false))).StatusCode);

        // The link works only once.
        using var reuse = await client.PostAsJsonAsync("/api/v1/account/reset-password", new ResetPasswordRequest(userId, token, "yet another pass 11"));
        await AssertProblemAsync(reuse, HttpStatusCode.BadRequest, AccountErrors.InvalidToken);
    }

    [Fact]
    public async Task Forgot_password_gives_the_same_answer_for_unknown_emails_and_sends_nothing()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();

        using var response = await client.PostAsJsonAsync("/api/v1/account/forgot-password", new ForgotPasswordRequest(email, null));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.DoesNotContain(factory.Emails.Sent, m => m.To == email);
    }

    [Fact]
    public async Task State_changing_requests_from_another_site_are_rejected()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/account/login")
        {
            Content = JsonContent.Create(new LoginRequest(NewEmail(), Password, false))
        };
        request.Headers.Add("Origin", "https://evil.example");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Requests_from_the_storefront_origin_are_accepted()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/account/register")
        {
            Content = JsonContent.Create(new RegisterRequest(NewEmail(), Password, null, null))
        };
        request.Headers.Add("Origin", ApiFactory.PublicUrl);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private async Task<CurrentUser> RegisterAsync(HttpClient client, string email) =>
        (await factory.SignUpAsync(client, email, Password))!;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }
}
