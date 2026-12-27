using System.Reflection;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration.UserSecrets;
using OnlineShop.Api.Common;
using OnlineShop.Api.Endpoints;
using OnlineShop.Api.Security;
using OnlineShop.Application;
using OnlineShop.Infrastructure;
using OnlineShop.Infrastructure.Persistence.Seeding;
using Serilog;

// "generate-vapid-keys": prints a new Web Push key pair for the WebPush section and exits (nothing else starts).
if (args.Contains("generate-vapid-keys", StringComparer.Ordinal))
{
    var (publicKey, privateKey) = OnlineShop.Infrastructure.Notifications.Vapid.GenerateKeys();
    Console.WriteLine($"WebPush:PublicKey  = {publicKey}");
    Console.WriteLine($"WebPush:PrivateKey = {privateKey}   (a secret: user-secrets or an environment variable)");
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, logger) => logger
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture));

var isOpenApiGeneration = IsOpenApiGeneration();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<OnlineShop.Application.Common.ICurrentUser, OnlineShop.Api.Security.HttpCurrentUser>();
builder.Services.AddScoped<OnlineShop.Application.Audit.IAuditActor, OnlineShop.Api.Security.HttpAuditActor>();
builder.Services.AddApplication(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration, persistDataProtectionKeys: !isOpenApiGeneration);

builder.Services.AddProblemDetails();
// A request an endpoint cannot bind answers 400 in Development too (minimal APIs throw there by default: a 500 and an
// error in the log); other BadHttpRequestExceptions (a body over the size limit) are answered by the handler.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
builder.Services.AddExceptionHandler<OnlineShop.Api.Common.BadRequestExceptionHandler>();
// Enums travel as their names ("Pending", "Suspended"), never as numbers: readable and safe to reorder. Numbers
// travel only as JSON numbers (never "12" strings), so the generated TypeScript types are plain numbers too.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
});
builder.Services.AddOpenApi();

// The API runs behind the Next.js server (and a reverse proxy); only trust forwarded headers from them.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
    ReverseProxySettings.Apply(options, builder.Configuration.GetSection(ReverseProxySettings.SectionName)));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Each visitor by its own address; the web server rendering pages for everyone is not limited (RateLimitPartitions).
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartitions.GlobalKey(context) is { } client
            ? RateLimitPartition.GetFixedWindowLimiter(
                client,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = builder.Configuration.GetValue("RateLimiting:PermitPerWindow", 300),
                    Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                    QueueLimit = 0
                })
            : RateLimitPartition.GetNoLimiter(RateLimitPartitions.Internal));

    // Much tighter limit for sign-in, sign-up, codes and recovery: slows down password guessing and email or SMS
    // flooding. Visitors by address; a signed-in user by account, so customers behind one address (mobile networks,
    // offices) do not use up each other's allowance with account pages.
    options.AddPolicy(AccountEndpoints.AuthRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            RateLimitPartitions.AuthKey(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitPerWindow", 20),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }));

    // Writing reviews (per address; the review service also caps reviews per customer and hour).
    options.AddPolicy(ReviewEndpoints.ReviewRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:ReviewPermitPerWindow", 10),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }));

    // Photo searches (per address): each runs the vision model on the server's processor.
    options.AddPolicy(ProductEndpoints.ImageSearchRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:ImageSearchPermitPerWindow", 10),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }));

    // Page views from the storefront (per address): a browser sends one per page, so this only stops scripts.
    options.AddPolicy(AnalyticsEndpoints.ViewRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:AnalyticsPermitPerWindow", 60),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }));

    // Contact form, newsletter sign-ups and order messages (per address): each can send an email.
    options.AddPolicy(MessageEndpoints.MessageRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:MessagePermitPerWindow", 10),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }));

    // Asking the AI assistant: every answer keeps the model busy for seconds. Its daily limits count a guest by the
    // cookie; the day's window here also holds for one who throws the cookie away.
    options.AddPolicy(AssistantEndpoints.RateLimitPolicy, context =>
        RateLimitPartition.Get(RateLimitPartitions.AuthKey(context), _ => RateLimiter.CreateChained(
            new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:AssistantPermitPerWindow", 8),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }),
            new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:AssistantPermitPerDay", 200),
                Window = TimeSpan.FromDays(1),
                QueueLimit = 0
            }))));

    // Product feeds (per address): Torob reads 100 items a call, so a whole catalogue takes many calls in a row.
    options.AddPolicy(FeedEndpoints.FeedRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:FeedPermitPerWindow", 300),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }));

    // Placing orders (per address): every order holds stock until it is paid, so a script must not lock up the shop.
    options.AddPolicy(CheckoutEndpoints.CheckoutRateLimitPolicy, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:CheckoutPermitPerWindow", 10),
                Window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:WindowSeconds", 60)),
                QueueLimit = 0
            }));
});

builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

var app = builder.Build();

// Checked after Build: only then is all configuration in place (tests add theirs while the host is built).
// Build-time OpenAPI generation runs without a database; everything else needs a connection string.
if (!isOpenApiGeneration && ConnectionStringCheck.Problem(app.Configuration, app.Environment,
        typeof(Program).Assembly.GetCustomAttribute<UserSecretsIdAttribute>()?.UserSecretsId) is { } problem)
    throw new InvalidOperationException(problem);

app.UseForwardedHeaders();
app.UseMiddleware<PublicOriginMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<SecurityHeadersMiddleware>();

// TLS ends at the reverse proxy; the API is reached over the private network only, so no HTTPS redirect here.
if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.UseSerilogRequestLogging(o => o.GetLevel = OnlineShop.Api.Common.RequestLogLevel.For);
app.UseMiddleware<OriginCheckMiddleware>();
// After authentication: the account policy counts a signed-in user by account (RateLimitPartitions.AuthKey).
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
    app.MapOpenApi();

// Liveness: the process answers. Readiness: the database is reachable too.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).DisableRateLimiting();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(OnlineShop.Infrastructure.DependencyInjection.DatabaseHealthCheckTag)
}).DisableRateLimiting();

app.MapStoreEndpoints();
app.MapProductEndpoints();
app.MapCompareEndpoints();
app.MapReviewEndpoints();
app.MapStorefrontSeoEndpoints();
app.MapContentEndpoints();
app.MapCartEndpoints();
app.MapCheckoutEndpoints();
app.MapOrderEndpoints();
app.MapPushEndpoints();
app.MapPaymentEndpoints();
app.MapAccountingEndpoints();
app.MapDashboardEndpoints();
app.MapAuditEndpoints();
app.MapCurrencyEndpoints();
app.MapBrandingEndpoints();
app.MapCatalogAdminEndpoints();
app.MapCatalogLibraryEndpoints();
app.MapSeoEndpoints();
app.MapCatalogTransferEndpoints();
app.MapInventoryEndpoints();
app.MapMediaEndpoints();
app.MapAccountEndpoints();
app.MapExternalLoginEndpoints();
app.MapTwoFactorEndpoints();
app.MapProfileEndpoints();
app.MapAddressEndpoints();
app.MapStaffEndpoints();
app.MapCustomerAdminEndpoints();
app.MapStoreSettingsEndpoints();
app.MapAnalyticsEndpoints();
app.MapFeedEndpoints();
app.MapMessageEndpoints();
app.MapAssistantEndpoints();

// Build-time OpenAPI generation starts the app without a database: skip migrations and seeding there.
if (!isOpenApiGeneration)
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<DataSeeder>().SeedAsync();
    // The admin's store settings are in effect from the first request on (StoreSettingsWorker keeps them fresh).
    await scope.ServiceProvider.GetRequiredService<OnlineShop.Application.Settings.StoreSettingsService>().LoadAsync();
}

await app.RunAsync();

static bool IsOpenApiGeneration() =>
    System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

/// <summary>Entry point marker, used by integration tests (<c>WebApplicationFactory&lt;Program&gt;</c>).</summary>
public partial class Program;
