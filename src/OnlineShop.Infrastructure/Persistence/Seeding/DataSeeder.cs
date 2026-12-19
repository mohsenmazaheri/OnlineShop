using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineShop.Infrastructure.Persistence.Seeding.Demo;
using OnlineShop.Application.Authorization;
using OnlineShop.Application.Inventory;
using OnlineShop.Infrastructure.Identity;

namespace OnlineShop.Infrastructure.Persistence.Seeding;

/// <summary>
/// Prepares the database at startup: applies migrations (when enabled), creates the roles and,
/// when credentials are configured, the first admin account. Safe to run on every start.
/// </summary>
public sealed partial class DataSeeder(
    AppDbContext db,
    RoleManager<IdentityRole> roleManager,
    UserManager<AppUser> userManager,
    IOptions<SeedOptions> options,
    ILogger<DataSeeder> logger,
    TimeProvider clock,
    DemoUserSeeder demoUsers,
    DemoCatalogSeeder demoCatalog,
    CurrencySeeder currencies,
    StockLedger ledger,
    Application.Accounting.LedgerService books)
{

    private readonly SeedOptions _options = options.Value;

    /// <summary>Runs at every start; each step only adds what is missing, so a later start changes nothing the admin set.</summary>
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (_options.MigrateOnStartup)
            await db.Database.MigrateAsync(cancellationToken);

        await EnsureRolesAsync();
        await EnsureAdminAsync();
        // The base currency and, on a new shop, the usual display currencies.
        await currencies.SeedAsync(cancellationToken);
        // Development-only test accounts (guarded inside; a no-op everywhere else).
        await demoUsers.SeedAsync();
        // Sample products for a demo shop (DemoCatalog:Enabled; off by default, fills the catalog once).
        await demoCatalog.SeedAsync(cancellationToken);
        // The default warehouse, and an opening ledger line for stock from before the ledger (or from the demo catalog).
        await ledger.DefaultWarehouseIdAsync(cancellationToken);
        await ledger.OpenUntrackedAsync(cancellationToken);
        // A new shop's chart of accounts (named in its default language); later starts leave the admin's chart alone.
        await books.EnsureDefaultChartAsync(cancellationToken);
    }

    private async Task EnsureRolesAsync()
    {
        foreach (var role in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
                EnsureSucceeded(await roleManager.CreateAsync(new IdentityRole(role)), $"create role '{role}'");
        }
    }

    private async Task EnsureAdminAsync()
    {
        if (string.IsNullOrWhiteSpace(_options.AdminEmail) || string.IsNullOrWhiteSpace(_options.AdminPassword))
        {
            LogAdminNotConfigured(logger, SeedOptions.SectionName);
            return;
        }

        var admin = await userManager.FindByEmailAsync(_options.AdminEmail);
        if (admin is null)
        {
            admin = new AppUser
            {
                UserName = _options.AdminEmail,
                Email = _options.AdminEmail,
                EmailConfirmed = true,
                DisplayName = "Admin",
                CreatedUtc = clock.GetUtcNow().UtcDateTime
            };
            EnsureSucceeded(await userManager.CreateAsync(admin, _options.AdminPassword), "create the admin user");
            LogAdminCreated(logger, _options.AdminEmail);
        }

        if (!await userManager.IsInRoleAsync(admin, AppRoles.Admin))
            EnsureSucceeded(await userManager.AddToRoleAsync(admin, AppRoles.Admin), "add the admin user to the Admin role");
    }

    /// <summary>Identity reports failures through results, not exceptions; ignoring them hides broken seeding.</summary>
    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}"));
            throw new InvalidOperationException($"Database seeding failed to {action}. {errors}");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "No admin account seeded: set {Section}:AdminEmail and {Section}:AdminPassword (e.g. with dotnet user-secrets).")]
    private static partial void LogAdminNotConfigured(ILogger logger, string section);

    [LoggerMessage(Level = LogLevel.Information, Message = "Admin account {Email} created.")]
    private static partial void LogAdminCreated(ILogger logger, string email);
}
