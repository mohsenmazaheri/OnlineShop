using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using MySql.EntityFrameworkCore.Extensions;
using Microsoft.Extensions.Options;
using OnlineShop.Application.Common;
using OnlineShop.Infrastructure;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.UnitTests.Infrastructure;

public sealed class DependencyInjectionTests
{
    [Fact]
    public void The_application_db_context_is_the_infrastructure_AppDbContext()
    {
        using var services = Build(withConnectionString: true);
        using var scope = services.CreateScope();

        var applicationDb = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

        Assert.Same(scope.ServiceProvider.GetRequiredService<AppDbContext>(), applicationDb);
    }

    [Fact]
    public void Password_policy_requires_eight_characters_and_locks_out_after_five_failures()
    {
        using var services = Build(withConnectionString: true);

        var identity = services.GetRequiredService<IOptions<IdentityOptions>>().Value;

        Assert.Equal(8, identity.Password.RequiredLength);
        Assert.True(identity.Password.RequireDigit);
        // Email OR phone: uniqueness is enforced by AppUserValidator and unique indexes instead.
        Assert.False(identity.User.RequireUniqueEmail);
        Assert.True(identity.Lockout.AllowedForNewUsers);
        Assert.Equal(5, identity.Lockout.MaxFailedAccessAttempts);
    }

    [Fact]
    public void A_missing_connection_string_fails_with_a_helpful_message_when_the_database_is_first_used()
    {
        using var services = Build(withConnectionString: false);
        using var scope = services.CreateScope();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<AppDbContext>());

        Assert.Contains("user-secrets", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PostgreSql_migrations_live_in_their_own_assembly()
    {
        Assert.Equal("OnlineShop.Infrastructure.Migrations.PostgreSql",
            DatabaseOptions.MigrationsAssemblyFor(DatabaseProvider.PostgreSql));
        Assert.Equal(typeof(OnlineShop.Infrastructure.Migrations.PostgreSql.Migrations.InitialCreate).Assembly.GetName().Name,
            DatabaseOptions.MigrationsAssemblyFor(DatabaseProvider.PostgreSql));
    }

    [Fact]
    public void SqlServer_migrations_live_in_their_own_assembly()
    {
        Assert.Equal(typeof(OnlineShop.Infrastructure.Migrations.SqlServer.Migrations.InitialCreate).Assembly.GetName().Name,
            DatabaseOptions.MigrationsAssemblyFor(DatabaseProvider.SqlServer));
    }

    [Fact]
    public void MySql_migrations_live_in_their_own_assembly()
    {
        Assert.Equal(typeof(OnlineShop.Infrastructure.Migrations.MySql.Migrations.InitialCreate).Assembly.GetName().Name,
            DatabaseOptions.MigrationsAssemblyFor(DatabaseProvider.MySql));
    }

    [Fact]
    public void An_unknown_provider_fails_clearly()
    {
        var ex = Assert.Throws<NotSupportedException>(() => DatabaseOptions.MigrationsAssemblyFor((DatabaseProvider)99));

        Assert.Contains("MySql", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MySql_is_configured_from_the_provider_setting()
    {
        using var services = Build(withConnectionString: true, DatabaseProvider.MySql);
        using var scope = services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.True(db.Database.IsMySql());
    }

    [Fact]
    public void SqlServer_is_configured_from_the_provider_setting()
    {
        using var services = Build(withConnectionString: true, DatabaseProvider.SqlServer);
        using var scope = services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.True(db.Database.IsSqlServer());
    }

    private static ServiceProvider Build(bool withConnectionString, DatabaseProvider provider = DatabaseProvider.PostgreSql)
    {
        var settings = new Dictionary<string, string?> { ["Database:Provider"] = provider.ToString() };
        if (withConnectionString)
            settings["ConnectionStrings:Default"] = provider switch
            {
                DatabaseProvider.SqlServer => "Server=localhost;Database=never_opened;Integrated Security=true",
                DatabaseProvider.MySql => "Server=127.0.0.1;Database=never_opened;User ID=test",
                _ => "Host=localhost;Database=never_opened;Username=test",
            };

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(configuration, persistDataProtectionKeys: false)
            .BuildServiceProvider();
    }
}
