namespace OnlineShop.Infrastructure.Persistence;

/// <summary>The database a deployment runs on (<c>Database:Provider</c>); each has its own migrations assembly.</summary>
public enum DatabaseProvider
{
    PostgreSql,
    SqlServer,
    MySql
}

/// <summary>Database selection (section <c>Database</c>, same section as <c>SeedOptions</c>).</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public const string ConnectionStringName = "Default";

    public DatabaseProvider Provider { get; set; } = DatabaseProvider.PostgreSql;

    /// <summary>Each provider keeps its migrations in its own assembly (schemas differ per provider).</summary>
    public static string MigrationsAssemblyFor(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.PostgreSql => "OnlineShop.Infrastructure.Migrations.PostgreSql",
        DatabaseProvider.SqlServer => "OnlineShop.Infrastructure.Migrations.SqlServer",
        DatabaseProvider.MySql => "OnlineShop.Infrastructure.Migrations.MySql",
        _ => throw new NotSupportedException($"Unknown database provider '{provider}'. Use PostgreSql, SqlServer or MySql.")
    };
}
