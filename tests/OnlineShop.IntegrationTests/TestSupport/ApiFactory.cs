using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OnlineShop.Application.Notifications;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MySql.Data.MySqlClient;
using Npgsql;
using OnlineShop.Infrastructure.Persistence;

namespace OnlineShop.IntegrationTests.TestSupport;

/// <summary>
/// Runs the real API against a fresh database that is created for the test class and dropped afterwards.
/// The server comes from <c>IntegrationTests:AdminConnection</c> (user-secrets locally) or the
/// <c>INTEGRATIONTESTS__ADMINCONNECTION</c> environment variable (CI); that login may create databases.
/// <c>IntegrationTests:Provider</c> picks the database (PostgreSql by default, SqlServer or MySql); the same tests run on each.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _databaseName;
    private readonly bool _keepDatabase;
    private static readonly IConfiguration Settings = new ConfigurationBuilder()
        .AddUserSecrets<ApiFactory>(optional: true)
        .AddEnvironmentVariables()
        .Build();

    private readonly string _adminConnection = ReadAdminConnection();

    /// <summary>The database these tests run on (<c>IntegrationTests:Provider</c>).</summary>
    public static DatabaseProvider Provider { get; } =
        Enum.Parse<DatabaseProvider>(Settings["IntegrationTests:Provider"] ?? nameof(DatabaseProvider.PostgreSql), ignoreCase: true);

    /// <summary>Tests of PostgreSQL-only features (full-text and trigram search) return at once on other databases.</summary>
    public static bool OnPostgreSql => Provider == DatabaseProvider.PostgreSql;

    public ApiFactory()
        : this(null)
    {
    }

    /// <param name="keptDatabase">
    /// A named database that is created when missing and kept afterwards (measurements that reuse a large catalogue);
    /// null for the usual fresh database per test class.
    /// </param>
    protected ApiFactory(string? keptDatabase)
    {
        if (keptDatabase is not null && !keptDatabase.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
            throw new ArgumentException("A kept database name has only lower-case letters, digits and '_'.", nameof(keptDatabase));
        _databaseName = keptDatabase ?? $"onlineshop_it_{Guid.NewGuid():N}";
        _keepDatabase = keptDatabase is not null;
    }

    public string ConnectionString => Provider switch
    {
        DatabaseProvider.SqlServer => new SqlConnectionStringBuilder(_adminConnection) { InitialCatalog = _databaseName }.ConnectionString,
        DatabaseProvider.MySql => new MySqlConnectionStringBuilder(_adminConnection) { Database = _databaseName }.ConnectionString,
        _ => new NpgsqlConnectionStringBuilder(_adminConnection) { Database = _databaseName }.ConnectionString,
    };

    /// <summary>PostgreSQL: the database the admin login connects to for CREATE/DROP DATABASE.</summary>
    public string MaintenanceDatabase => new NpgsqlConnectionStringBuilder(_adminConnection).Database ?? "postgres";

    /// <summary>Extra configuration for a test class (e.g. tight rate limits).</summary>
    protected virtual IReadOnlyDictionary<string, string?> ConfigurationOverrides => new Dictionary<string, string?>();

    /// <summary>Services a test class replaces.</summary>
    protected virtual void ConfigureServices(IServiceCollection services)
    {
    }

    public async Task InitializeAsync()
    {
        if (Provider == DatabaseProvider.SqlServer)
        {
            await SqlServerAsync(_keepDatabase
                ? $"IF DB_ID(N'{_databaseName}') IS NULL CREATE DATABASE [{_databaseName}]"
                : $"CREATE DATABASE [{_databaseName}]");
            return;
        }
        if (Provider == DatabaseProvider.MySql)
        {
            await MySqlAsync($"CREATE DATABASE {(_keepDatabase ? "IF NOT EXISTS " : "")}`{_databaseName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_bin");
            await MigrateMySqlAsync();
            return;
        }
        await using var connection = new NpgsqlConnection(_adminConnection);
        await connection.OpenAsync();
        if (_keepDatabase)
        {
            await using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
            exists.Parameters.AddWithValue("name", _databaseName);
            if (await exists.ExecuteScalarAsync() is not null)
                return;
        }
        await using var command = new NpgsqlCommand($"CREATE DATABASE \"{_databaseName}\" ENCODING 'UTF8' TEMPLATE template0", connection);
        await command.ExecuteNonQueryAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        if (Provider == DatabaseProvider.SqlServer)
        {
            SqlConnection.ClearAllPools();
            if (!_keepDatabase)
                await SqlServerAsync($"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]");
            return;
        }
        if (Provider == DatabaseProvider.MySql)
        {
            MySqlConnection.ClearAllPools();
            if (!_keepDatabase)
                await MySqlAsync($"DROP DATABASE IF EXISTS `{_databaseName}`");
            return;
        }
        NpgsqlConnection.ClearAllPools();
        if (_keepDatabase)
            return;
        await using var connection = new NpgsqlConnection(_adminConnection);
        await connection.OpenAsync();
        // Dropping waits for checkpoints and can exceed Npgsql's 30 s default on a busy machine; a cancelled drop leaves
        // the database behind and fails the run.
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)", connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // "Testing": no developer user-secrets are loaded, so nothing points at the dev database.
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = ConnectionString,
                ["Database:Provider"] = Provider.ToString(),
                // MySQL: migrated by InitializeAsync, one test class at a time (MigrateMySqlAsync).
                ["Database:MigrateOnStartup"] = (Provider != DatabaseProvider.MySql).ToString(),
                ["Store:Name"] = "Test Shop",
                // Never call the internet from tests.
                ["ExchangeRates:Provider"] = "None",
                ["Store:DefaultLocale"] = "fa",
                ["Store:Locales"] = "fa,en",
                ["Store:PublicUrl"] = PublicUrl,
                ["Store:PhoneRegion"] = "IR",
                // The test client talks plain HTTP.
                ["Auth:SecureCookies"] = "false",
                // Account tests sign in many times; the auth limit itself is tested separately.
                ["RateLimiting:AuthPermitPerWindow"] = "1000"
            };
            foreach (var (key, value) in ConfigurationOverrides)
                settings[key] = value;
            config.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            // Capture emails instead of writing files.
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            // Tests work through the search queues themselves; a background run at the same moment would rebuild
            // the same documents concurrently and make them flaky.
            foreach (var worker in services.Where(d => d.ImplementationType == typeof(OnlineShop.Infrastructure.Search.SearchIndexWorker)).ToList())
                services.Remove(worker);
            ConfigureServices(services);
        });
    }

    /// <summary>Plain HTTP like the test client: an https public address would make the API mark cookies Secure.</summary>
    public const string PublicUrl = "http://shop.test";

    /// <summary>Emails the API sent during this test class.</summary>
    public CapturingEmailSender Emails { get; } = new();

    /// <summary>A statement on the SQL Server instance itself (master), with time for a drop on a busy machine.</summary>
    private async Task SqlServerAsync(string sql)
    {
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(_adminConnection) { InitialCatalog = "master" }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync();
    }

    private static readonly SemaphoreSlim MySqlMigrations = new(1, 1);

    /// <summary>
    /// EF Core's migration lock on MySQL is one named lock for the whole server (GET_LOCK), and the MySQL driver waits
    /// for it by blocking its thread. Test classes migrating at once then fill xUnit's threads with waiters while the
    /// holder needs one of them to go on: the run hangs. Here the classes migrate in turn, waiting without a thread.
    /// A shop's API is its own process and migrates on start as usual.
    /// </summary>
    private async Task MigrateMySqlAsync()
    {
        await MySqlMigrations.WaitAsync();
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseMySQL(ConnectionString, mysql => mysql.MigrationsAssembly(DatabaseOptions.MigrationsAssemblyFor(DatabaseProvider.MySql)))
                .UseSnakeCaseNamingConvention()
                .Options;
            await using var db = new AppDbContext(options);
            await db.Database.MigrateAsync();
        }
        finally
        {
            MySqlMigrations.Release();
        }
    }

    /// <summary>A statement on the MySQL server itself (no database selected).</summary>
    private async Task MySqlAsync(string sql)
    {
        await using var connection = new MySqlConnection(new MySqlConnectionStringBuilder(_adminConnection) { Database = "" }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new MySqlCommand(sql, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync();
    }

    private static string ReadAdminConnection()
    {
        return Settings["IntegrationTests:AdminConnection"]
            ?? throw new InvalidOperationException(
                "Integration tests need a database login that may create databases (PostgreSQL: CREATEDB). Set IntegrationTests:AdminConnection with " +
                "'dotnet user-secrets set IntegrationTests:AdminConnection \"Host=...;Username=...;Password=...\" " +
                "--project tests/OnlineShop.IntegrationTests' or the INTEGRATIONTESTS__ADMINCONNECTION environment variable.");
    }
}
