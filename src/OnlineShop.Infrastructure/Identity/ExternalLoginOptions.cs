using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Settings;

namespace OnlineShop.Infrastructure.Identity;

/// <summary>
/// Section <c>Auth:External</c>. A provider is offered only when its credentials are set (secrets belong in
/// user-secrets / environment variables). Iran deployments leave all of them empty.
/// </summary>
public sealed class ExternalLoginOptions
{
    public const string SectionName = "Auth:External";

    public ProviderCredentials Google { get; set; } = new();
    public ProviderCredentials Facebook { get; set; } = new();
    public ProviderCredentials Microsoft { get; set; } = new();

    /// <summary>One provider's OAuth app; both values must be set before the provider is offered.</summary>
    public sealed class ProviderCredentials
    {
        /// <summary>OAuth client id (Facebook: App ID).</summary>
        public string? ClientId { get; set; }

        /// <summary>OAuth client secret (Facebook: App Secret).</summary>
        public string? ClientSecret { get; set; }

        public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
    }

    /// <summary>The credentials of a provider slug from <c>ExternalProviders</c>; throws for an unknown one.</summary>
    public ProviderCredentials For(string provider) => provider switch
    {
        ExternalProviders.Google => Google,
        ExternalProviders.Facebook => Facebook,
        ExternalProviders.Microsoft => Microsoft,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown external provider.")
    };
}

/// <summary>Maps provider slugs to ASP.NET Core authentication scheme names and OAuth callback paths.</summary>
public static class ExternalSchemes
{
    /// <summary>The authentication scheme name registered for a provider slug.</summary>
    public static string For(string provider) => provider switch
    {
        ExternalProviders.Google => "Google",
        ExternalProviders.Facebook => "Facebook",
        ExternalProviders.Microsoft => "Microsoft",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown external provider.")
    };

    /// <summary>The provider slug of a scheme name, or null when the scheme is not an external login.</summary>
    public static string? ProviderForScheme(string scheme) =>
        ExternalProviders.All.FirstOrDefault(p => string.Equals(For(p), scheme, StringComparison.Ordinal));

    /// <summary>
    /// Where the provider sends the browser back. It is under /api/v1 so the storefront's proxy forwards it to the API.
    /// Register https://{shop}/api/v1/account/external/{provider}/oauth-callback in the provider's console.
    /// </summary>
    public static string CallbackPath(string provider) => $"/api/v1/account/external/{provider}/oauth-callback";
}

/// <summary>Providers with credentials, read at runtime (settings can change between deployments of the same image).</summary>
public sealed class ConfiguredExternalProviders(IOptionsMonitor<ExternalLoginOptions> options, IStoreSettings settings) : IExternalLoginProviders
{
    public IReadOnlyList<string> Configured =>
        ExternalProviders.All.Where(p => options.CurrentValue.For(p).IsConfigured).ToList();

    /// <summary>Configured and not turned off by the admin.</summary>
    public IReadOnlyList<string> Enabled => Configured.Where(settings.LoginOn).ToList();
}
