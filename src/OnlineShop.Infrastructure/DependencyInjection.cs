using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Accounts;
using OnlineShop.Application.Common;
using OnlineShop.Application.Notifications;
using OnlineShop.Application.Pricing;
using OnlineShop.Application.Staff;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.Infrastructure.Notifications;
using OnlineShop.Infrastructure.Persistence;
using OnlineShop.Infrastructure.Persistence.Interceptors;
using OnlineShop.Infrastructure.Persistence.Seeding;
using OnlineShop.Infrastructure.Persistence.Seeding.Demo;
using OnlineShop.Infrastructure.Pricing;
using OnlineShop.Infrastructure.Media;
using OnlineShop.Application.Media;

namespace OnlineShop.Infrastructure;

/// <summary>Registers everything the Application layer's interfaces need: database, Identity, senders, gateways, search, workers.</summary>
public static class DependencyInjection
{
    /// <summary>Tag of the database health check; <c>/health/ready</c> runs only checks with it.</summary>
    public const string DatabaseHealthCheckTag = "db";

    /// <param name="persistDataProtectionKeys">
    /// False only for tools that build the host without a database (build-time OpenAPI generation).
    /// </param>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, IConfiguration configuration, bool persistDataProtectionKeys = true)
    {
        // Read when the first context is made, never here: a test host adds its configuration after registration.
        services.AddOptions<DatabaseOptions>().Bind(configuration.GetSection(DatabaseOptions.SectionName));

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AuditableEntityInterceptor>();
        services.AddScoped<SearchOutboxInterceptor>();
        services.AddScoped<AuditLogInterceptor>();
        services.AddOptions<SlowQueryOptions>().Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<SlowQueryInterceptor>();
        // Hosts without web requests have nobody to audit (the API registers the request's actor first).
        services.TryAddScoped<Application.Audit.IAuditActor, Application.Audit.NoAuditActor>();

        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            // Resolved when a context is first created, so tools that only build the host
            // (OpenAPI generation at build time) work without a database.
            var connectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName)
                ?? throw new InvalidOperationException(
                    $"Connection string '{DatabaseOptions.ConnectionStringName}' is missing. Set it with dotnet " +
                    "user-secrets (development) or the ConnectionStrings__Default environment variable.");
            ConfigureProvider(options, sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.Provider, connectionString);
            options.UseSnakeCaseNamingConvention()
                .AddInterceptors(
                    sp.GetRequiredService<AuditableEntityInterceptor>(), sp.GetRequiredService<SearchOutboxInterceptor>(),
                    sp.GetRequiredService<AuditLogInterceptor>(), sp.GetRequiredService<SlowQueryInterceptor>());
        });
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<Application.Analytics.IVisitCounter, Analytics.VisitCounter>();
        services.AddScoped<Application.Analytics.INotFoundCounter, Analytics.VisitCounter>();
        services.AddOptions<Feeds.TorobFeedOptions>()
            .Bind(configuration.GetSection(Feeds.TorobFeedOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<Application.Feeds.ITorobTokens, Feeds.TorobTokens>();
        // PostgreSQL searches with full-text and trigrams; other databases keep the simple engine.
        services.Replace(ServiceDescriptor.Scoped<Application.Search.IDatabaseProductSearch>(sp =>
            sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.Provider == DatabaseProvider.PostgreSql
                ? ActivatorUtilities.CreateInstance<Search.PostgresProductSearch>(sp)
                : ActivatorUtilities.CreateInstance<Application.Search.SimpleProductSearch>(sp)));

        AddIdentityAndAuth(services, configuration);
        AddEmail(services, configuration);
        AddSms(services, configuration);
        AddExternalLogins(services, configuration);

        // Keys in the database: survive restarts and container replacement, shared by every app instance.
        // The application name isolates the keys and must never change (it predates the OnlineShop rename):
        // a new name would invalidate every session cookie, remember-device cookie and reset/confirmation link.
        var dataProtection = services.AddDataProtection().SetApplicationName("OnlineShop");
        if (persistDataProtectionKeys)
            dataProtection.PersistKeysToDbContext<AppDbContext>();

        services.Configure<SeedOptions>(configuration.GetSection(SeedOptions.SectionName));
        services.Configure<DemoUserOptions>(configuration.GetSection(DemoUserOptions.SectionName));
        services.AddScoped<DemoUserSeeder>();
        services.Configure<DemoCatalogOptions>(configuration.GetSection(DemoCatalogOptions.SectionName));
        services.AddSingleton<Application.Features.IShopEnvironment, ShopEnvironment>();
        services.AddScoped<DemoCatalogSeeder>();
        services.AddScoped<CurrencySeeder>();
        AddExchangeRates(services, configuration);
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        services.AddSingleton<Application.Search.IImageEmbedder, Search.ClipImageEmbedder>();
        services.AddScoped<Application.Search.IProductImageFiles, Search.ProductImageFiles>();
        services.AddSingleton<OnlineShop.Application.Catalog.Transfer.ITableFile, Transfer.XlsxTableFile>();
        services.AddSingleton<OnlineShop.Application.Accounting.IReportWorkbook, Accounting.XlsxReportWorkbook>();
        services.AddScoped<DataSeeder>();

        services.AddHealthChecks()
            .AddDbContextCheck<AppDbContext>("database", tags: [DatabaseHealthCheckTag]);

        return services;
    }

    /// <summary>Cookie name of the sign-in session (HttpOnly; the browser receives it through the web app's proxy).</summary>
    public const string AuthCookieName = "os_session";

    private static void AddIdentityAndAuth(IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.AddIdentityCore<AppUser>(o =>
            {
                // Email OR phone, each unique when present: enforced by AppUserValidator (+ unique indexes).
                o.User.RequireUniqueEmail = false;
                o.Password.RequiredLength = PasswordRules.MinLength;
                o.Password.RequireDigit = true;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireLowercase = false;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.SignIn.RequireConfirmedAccount = false;
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager<AppSignInManager>()
            .AddUserValidator<AppUserValidator>()
            .AddDefaultTokenProviders();

        // Reset/confirmation links stay valid for a short time only.
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(2));

        // The periodic security-stamp check rebuilds the session from the database; keep how the user signed in
        // (auth_time, amr=mfa) instead of silently dropping it.
        // Re-check every minute (default 30): a suspended account or removed staff role must lose access quickly.
        services.Configure<SecurityStampValidatorOptions>(o =>
        {
            o.ValidationInterval = TimeSpan.FromMinutes(1);
            o.OnRefreshingPrincipal = SignInClaims.PreserveOnRefresh;
        });

        // Read through IOptions when the cookie handler is first used, not while registering services:
        // configuration sources added later (environment, tests) must be honoured.
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IOptions<AuthOptions>>((cookie, authOptions) =>
        {
            var auth = authOptions.Value;
            cookie.Cookie.Name = AuthCookieName;
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.Cookie.SecurePolicy = auth.SecureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            cookie.ExpireTimeSpan = TimeSpan.FromDays(auth.RememberMeDays);
            cookie.SlidingExpiration = true;
            // An API answers with status codes; the web app decides where to send the user.
            cookie.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            cookie.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

        services.AddAuthorization();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddSingleton<IPhoneNumberNormalizer, PhoneNumberNormalizer>();
        services.AddScoped<IAccountIdentity, IdentityAccountService>();
        services.AddScoped<ITwoFactorIdentity, TwoFactorIdentity>();
        services.AddScoped<IAccountDataIdentity, IdentityAccountDataService>();
        services.AddScoped<IStaffIdentity, StaffIdentity>();
        services.AddScoped<OnlineShop.Application.Customers.ICustomerDirectory, CustomerDirectory>();
    }

    private static void AddEmail(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .ValidateDataAnnotations();

        services.AddScoped<SmtpEmailSender>();
        services.AddScoped<PickupDirectoryEmailSender>();
        // Chosen per resolution from the bound options (not read once at registration time).
        services.AddScoped<IEmailSender>(sp =>
            sp.GetRequiredService<IOptions<EmailOptions>>().Value.Delivery == EmailDelivery.Smtp
                ? sp.GetRequiredService<SmtpEmailSender>()
                : sp.GetRequiredService<PickupDirectoryEmailSender>());
    }

    private static void AddExternalLogins(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ExternalLoginOptions>().Bind(configuration.GetSection(ExternalLoginOptions.SectionName));
        services.AddSingleton<IExternalLoginProviders, ConfiguredExternalProviders>();
        services.AddHttpContextAccessor();
        services.AddScoped<ExternalAuthGateway>();

        // All three handlers are always registered (the image is shared by every shop); a provider without
        // credentials gets a placeholder and is never offered or challenged (see IExternalLoginProviders).
        services.AddAuthentication()
            .AddGoogle(ExternalSchemes.For(ExternalProviders.Google), _ => { })
            .AddFacebook(ExternalSchemes.For(ExternalProviders.Facebook), _ => { })
            .AddMicrosoftAccount(ExternalSchemes.For(ExternalProviders.Microsoft), _ => { });

        static void Common(RemoteAuthenticationOptions o, string provider, ExternalLoginOptions ext, AuthOptions auth)
        {
            o.SignInScheme = IdentityConstants.ExternalScheme;
            o.CallbackPath = ExternalSchemes.CallbackPath(provider);
            // Lax works for the provider's top-level redirect back, and also on plain-HTTP test instances.
            o.CorrelationCookie.SameSite = SameSiteMode.Lax;
            o.CorrelationCookie.SecurePolicy = auth.SecureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            // Cancelled at the provider, expired or forged state: back to the login page with a message instead of a 500.
            o.Events.OnRemoteFailure = context =>
            {
                var locale = context.HttpContext.RequestServices.GetRequiredService<IOptions<OnlineShop.Application.Common.StoreOptions>>().Value.DefaultLocale;
                context.Response.Redirect($"/{locale}/account/login?error=external_failed");
                context.HandleResponse();
                return Task.CompletedTask;
            };
        }

        services.AddOptions<Microsoft.AspNetCore.Authentication.Google.GoogleOptions>(ExternalSchemes.For(ExternalProviders.Google))
            .Configure<IOptions<ExternalLoginOptions>, IOptions<AuthOptions>>((o, ext, auth) =>
            {
                var c = ext.Value.Google;
                o.ClientId = c.IsConfigured ? c.ClientId! : "not-configured";
                o.ClientSecret = c.IsConfigured ? c.ClientSecret! : "not-configured";
                o.ClaimActions.MapJsonKey("email_verified", "email_verified");
                Common(o, ExternalProviders.Google, ext.Value, auth.Value);
            });
        services.AddOptions<Microsoft.AspNetCore.Authentication.Facebook.FacebookOptions>(ExternalSchemes.For(ExternalProviders.Facebook))
            .Configure<IOptions<ExternalLoginOptions>, IOptions<AuthOptions>>((o, ext, auth) =>
            {
                var c = ext.Value.Facebook;
                o.AppId = c.IsConfigured ? c.ClientId! : "not-configured";
                o.AppSecret = c.IsConfigured ? c.ClientSecret! : "not-configured";
                Common(o, ExternalProviders.Facebook, ext.Value, auth.Value);
            });
        services.AddOptions<Microsoft.AspNetCore.Authentication.MicrosoftAccount.MicrosoftAccountOptions>(ExternalSchemes.For(ExternalProviders.Microsoft))
            .Configure<IOptions<ExternalLoginOptions>, IOptions<AuthOptions>>((o, ext, auth) =>
            {
                var c = ext.Value.Microsoft;
                o.ClientId = c.IsConfigured ? c.ClientId! : "not-configured";
                o.ClientSecret = c.IsConfigured ? c.ClientSecret! : "not-configured";
                Common(o, ExternalProviders.Microsoft, ext.Value, auth.Value);
            });
    }

    private static void AddSms(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SmsOptions>()
            .Bind(configuration.GetSection(SmsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Replaces the Application default (no SMS): on whenever a provider is configured.
        services.AddSingleton<ISmsCapability, ConfiguredSmsCapability>();

        static void Http(HttpClient client, string baseAddress)
        {
            client.BaseAddress = new Uri(baseAddress);
            client.Timeout = TimeSpan.FromSeconds(15);
        }
        services.AddHttpClient<KavenegarSmsSender>(c => Http(c, KavenegarSmsSender.BaseAddress));

        // Web Push (optional, on with VAPID keys); replaces the Application default (no push).
        services.AddOptions<WebPushOptions>().Bind(configuration.GetSection(WebPushOptions.SectionName));
        services.AddHttpClient<WebPushSender>(c => c.Timeout = TimeSpan.FromSeconds(15));
        services.AddScoped<IWebPushSender>(sp => sp.GetRequiredService<WebPushSender>());
        services.AddHttpClient<SmsIrSmsSender>(c => Http(c, SmsIrSmsSender.BaseAddress));
        services.AddHttpClient<TwilioSmsSender>(c => Http(c, TwilioSmsSender.BaseAddress));
        services.AddScoped<PickupSmsSender>();

        // Chosen per resolution from the bound options (not read once at registration time).
        services.AddScoped<ISmsSender>(sp => sp.GetRequiredService<IOptions<SmsOptions>>().Value.Provider switch
        {
            SmsProvider.Pickup => sp.GetRequiredService<PickupSmsSender>(),
            SmsProvider.Kavenegar => sp.GetRequiredService<KavenegarSmsSender>(),
            SmsProvider.SmsIr => sp.GetRequiredService<SmsIrSmsSender>(),
            SmsProvider.Twilio => sp.GetRequiredService<TwilioSmsSender>(),
            _ => new DisabledSmsSender()
        });
    }

    internal static void ConfigureProvider(DbContextOptionsBuilder options, DatabaseProvider provider, string connectionString)
    {
        var migrationsAssembly = DatabaseOptions.MigrationsAssemblyFor(provider);
        switch (provider)
        {
            case DatabaseProvider.PostgreSql:
                options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(migrationsAssembly));
                break;
            case DatabaseProvider.SqlServer:
                // No retrying execution strategy: the use cases open their own transactions (InTransactionAsync).
                options.UseSqlServer(connectionString, sql => sql.MigrationsAssembly(migrationsAssembly));
                break;
            case DatabaseProvider.MySql:
                options.UseMySQL(connectionString, mysql => mysql.MigrationsAssembly(migrationsAssembly));
                break;
            default:
                throw new NotSupportedException($"Database provider '{provider}' is not implemented yet.");
        }
    }

    /// <summary>
    /// Automatic display rates: the source chosen by ExchangeRates:Provider (read at runtime, so tests and environment
    /// variables can switch it off) and the background job that refreshes them.
    /// </summary>
    private static void AddExchangeRates(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ExchangeRateOptions>()
            .Bind(configuration.GetSection(ExchangeRateOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddHttpClient<CurrencyApiRateSource>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.Replace(ServiceDescriptor.Scoped<IExchangeRateSource>(sp =>
            sp.GetRequiredService<IOptions<ExchangeRateOptions>>().Value.Provider == ExchangeRateProvider.CurrencyApi
                ? sp.GetRequiredService<CurrencyApiRateSource>()
                : new NoExchangeRateSource()));
        services.AddHostedService<ExchangeRateSyncWorker>();
        services.AddHostedService<Inventory.ReservationExpiryWorker>();
        services.AddHostedService<Catalog.SaleExpiryWorker>();
        services.AddHostedService<Search.ImageVectorWorker>();
        services.AddHostedService<Sales.SalesMaintenanceWorker>();
        services.AddHostedService<Notifications.WishlistAlertWorker>();
        // The assistant's model: Ollama when it is configured, else the demo's script (offered only in a showcase).
        services.AddHttpClient(Assistant.OllamaAssistantAgent.HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<Assistant.OllamaAssistantAgent>();
        services.AddSingleton<Assistant.ScriptedAssistantAgent>();
        services.AddSingleton<Application.Assistant.IAssistantAgent>(sp => sp.GetRequiredService<IOptions<Application.Assistant.AssistantOptions>>().Value.IsConfigured
            ? sp.GetRequiredService<Assistant.OllamaAssistantAgent>()
            : sp.GetRequiredService<Assistant.ScriptedAssistantAgent>());
        services.AddHostedService<Assistant.AssistantMaintenanceWorker>();
        services.AddHostedService<Accounting.AccountingWorker>();
        services.AddHostedService<Settings.StoreSettingsWorker>();
        // Payment gateways (each one is offered only when configured).
        services.AddSingleton<Application.Payments.IPaymentGateway, Payments.TestPaymentGateway>();
        services.AddOptions<Payments.ZarinPalOptions>()
            .Bind(configuration.GetSection(Payments.ZarinPalOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddHttpClient<Payments.ZarinPalGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<Application.Payments.IPaymentGateway>(sp => sp.GetRequiredService<Payments.ZarinPalGateway>());
        services.AddOptions<Payments.MellatOptions>().Bind(configuration.GetSection(Payments.MellatOptions.SectionName));
        services.AddHttpClient<Payments.MellatGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<Application.Payments.IPaymentGateway>(sp => sp.GetRequiredService<Payments.MellatGateway>());
        services.AddOptions<Payments.SadadOptions>().Bind(configuration.GetSection(Payments.SadadOptions.SectionName));
        services.AddHttpClient<Payments.SadadGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<Application.Payments.IPaymentGateway>(sp => sp.GetRequiredService<Payments.SadadGateway>());
        services.AddOptions<Payments.StripeOptions>().Bind(configuration.GetSection(Payments.StripeOptions.SectionName));
        services.AddHttpClient<Payments.StripeGateway>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<Application.Payments.IPaymentGateway>(sp => sp.GetRequiredService<Payments.StripeGateway>());
        services.AddSingleton<Payments.StripeWebhook>();
        services.AddOptions<Payments.PayPalOptions>().Bind(configuration.GetSection(Payments.PayPalOptions.SectionName));
        services.AddSingleton<Payments.PayPalAccessTokens>();
        services.AddHttpClient<Payments.PayPalGateway>(c => c.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<Application.Payments.IPaymentGateway>(sp => sp.GetRequiredService<Payments.PayPalGateway>());
        services.AddSingleton<OnlineShop.Application.Sales.IOrderLinks, Sales.DataProtectionOrderLinks>();
        services.AddSingleton<ISignedTokens, Notifications.DataProtectionSignedTokens>();
        services.AddHostedService<Search.SearchIndexWorker>();
        AddSearchEngine(services);
    }

    /// <summary>
    /// The external search engine's client (OpenSearch and Elasticsearch speak the same REST API for what the shop
    /// uses). Its address and credentials are read at runtime; it is only called when Search:Provider names it.
    /// </summary>
    private static void AddSearchEngine(IServiceCollection services)
    {
        services.AddHttpClient<Search.HttpSearchEngine>((sp, client) =>
        {
            var engine = sp.GetRequiredService<IOptions<Application.Search.SearchOptions>>().Value.Engine;
            Search.HttpSearchEngine.Configure(client, engine);
        });
        services.AddScoped<Application.Search.ISearchEngine>(sp => sp.GetRequiredService<Search.HttpSearchEngine>());
    }
}
