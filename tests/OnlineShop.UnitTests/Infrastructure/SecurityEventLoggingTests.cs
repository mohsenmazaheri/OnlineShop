using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OnlineShop.Application.Accounts;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.UnitTests.Application;
using OnlineShop.UnitTests.TestSupport;

namespace OnlineShop.UnitTests.Infrastructure;

/// <summary>Sign-in failures reach the security log (OWASP A09), on the real Identity sign-in manager.</summary>
public sealed class SecurityEventLoggingTests : IDisposable
{
    private const string Password = "correct horse 12";
    private readonly SecurityEventsTests.ListLogger _log = new();
    private readonly IdentityTestHost _host;

    public SecurityEventLoggingTests() =>
        _host = new IdentityTestHost(s =>
        {
            s.AddSingleton(new SecurityEvents(_log));
            s.AddScoped<IdentityAccountService>();
            s.AddScoped<TwoFactorIdentity>();
        });

    public void Dispose() => _host.Dispose();

    private IdentityAccountService Accounts => _host.Get<IdentityAccountService>();

    private IReadOnlyList<int> Events => _log.Entries.Select(e => e.Id).ToList();

    [Fact]
    public async Task A_wrong_password_is_logged_with_the_account_id_and_the_lockout_after_five()
    {
        var user = await _host.CreateUserAsync(Password);
        var identifier = new LoginIdentifier(user.Email, null);

        for (var i = 0; i < 5; i++)
            await Accounts.PasswordSignInAsync(identifier, "wrong password 1", rememberMe: false);

        Assert.Equal([4001, 4001, 4001, 4001, 4002], Events);
        Assert.Contains(user.Id, _log.Entries[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain(user.Email!, string.Join(" ", _log.Entries.Select(e => e.Message)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_good_password_logs_nothing_and_an_unknown_account_logs_without_the_identifier()
    {
        var user = await _host.CreateUserAsync(Password);

        Assert.Equal(SignInStatus.Succeeded, (await Accounts.PasswordSignInAsync(new LoginIdentifier(user.Email, null), Password, false)).Status);
        Assert.Empty(Events);

        await Accounts.PasswordSignInAsync(new LoginIdentifier("nobody@example.com", null), Password, false);
        Assert.Equal([4003], Events);
        Assert.DoesNotContain("nobody", _log.Entries[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unconfirmed_email_does_not_sign_in_but_its_password_is_still_checked_and_counted()
    {
        var user = await _host.CreateUserAsync(Password, emailConfirmed: false);
        var identifier = new LoginIdentifier(user.Email, null);

        Assert.Equal((SignInStatus.EmailNotConfirmed, user.Id), await Accounts.PasswordSignInAsync(identifier, Password, false));
        Assert.Empty(_host.IssuedCookies);
        Assert.Equal((SignInStatus.InvalidCredentials, (string?)null), await Accounts.PasswordSignInAsync(identifier, "wrong password 1", false));
        Assert.Equal([4001], Events);
    }

    [Fact]
    public async Task A_wrong_second_step_code_and_a_used_recovery_code_are_logged()
    {
        var user = await _host.CreateUserAsync(Password);
        var codes = await _host.Get<TwoFactorIdentity>().EnableAsync(user.Id);
        await _host.Users.ResetAuthenticatorKeyAsync(user);

        // The first step leaves the pending user in the two-factor cookie; the next request sends it back.
        Assert.Equal(SignInStatus.TwoFactorRequired, (await Accounts.PasswordSignInAsync(new LoginIdentifier(user.Email, null), Password, false)).Status);
        var pending = _host.IssuedCookies.Single(c => c.StartsWith(IdentityConstants.TwoFactorUserIdScheme, StringComparison.Ordinal));
        _host.Http.Request.Headers.Cookie = pending.Split(';')[0];

        var twoFactor = _host.Get<TwoFactorIdentity>();
        Assert.Equal(SignInStatus.InvalidCredentials, (await twoFactor.AuthenticatorSignInAsync("000000", false, false)).Status);
        Assert.Equal(SignInStatus.Succeeded, (await twoFactor.RecoveryCodeSignInAsync(codes[0])).Status);

        Assert.Equal([4004, 4005], Events);
        Assert.Equal($"Second sign-in step failed for user {user.Id} (authenticator).", _log.Entries[0].Message);
    }
}
