using System.Text.RegularExpressions;
using Npgsql;
using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests.Deploy;

/// <summary>
/// The backup container's scripts (deploy/backup) against a real, migrated shop database: backup, the restore drill,
/// restore, retention and the schedule. PostgreSQL only, and only with <c>IntegrationTests:DeployScripts</c>
/// (see <see cref="ShellScripts"/>); CI also runs them in the postgres:18-alpine image itself (busybox).
/// </summary>
public sealed partial class BackupScriptTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("os-backup-").FullName;

    private static bool Runs => ShellScripts.Enabled && ApiFactory.OnPostgreSql;

    private string Backups => Path.Combine(_root, "backups");

    private string Media => Path.Combine(_root, "media");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_backup_set_is_verified_and_restores_the_database_and_media()
    {
        if (!Runs)
            return;
        await ReadyAsync();
        Directory.CreateDirectory(Path.Combine(Media, "0195", "a1"));
        await File.WriteAllBytesAsync(Path.Combine(Media, "0195", "a1", "1200.webp"), [1, 2, 3, 4]);
        var roles = await ScalarAsync<long>("SELECT count(*) FROM roles");

        var backup = await RunAsync("backup/backup.sh", "manual");

        Assert.True(backup.ExitCode == 0, backup.ToString());
        var name = backup.LastLine;
        Assert.Matches(SetName(), name);
        var set = Path.Combine(Backups, name);
        Assert.Equal(["SHA256SUMS", "database.dump", "manifest.txt", "media.tar.gz"],
            Directory.GetFiles(set).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        var manifest = await ManifestAsync(set);
        Assert.Equal(await ScalarAsync<string>("SELECT * FROM \"__EFMigrationsHistory\" ORDER BY 1 DESC LIMIT 1"), manifest["migration"]);
        Assert.True(int.Parse(manifest["tables"], System.Globalization.CultureInfo.InvariantCulture) > 50);
        Assert.Equal("1", manifest["media_files"]);
        Assert.Contains("verified", backup.Error, StringComparison.Ordinal);
        Assert.False(await DatabaseExistsAsync(Database + "_verify"), "The drill drops its scratch database.");
        Assert.True(File.Exists(Path.Combine(Backups, ".last-success")));

        // Changes after the backup: an extra table, a lost image, a new one.
        await ExecuteAsync("CREATE TABLE restore_probe (id int)");
        File.Delete(Path.Combine(Media, "0195", "a1", "1200.webp"));
        await File.WriteAllTextAsync(Path.Combine(Media, "later.webp"), "x");

        var restore = await RunAsync("backup/restore.sh", "--replace", name);

        Assert.True(restore.ExitCode == 0, restore.ToString());
        NpgsqlConnection.ClearAllPools();
        Assert.Equal(roles, await ScalarAsync<long>("SELECT count(*) FROM roles"));
        Assert.Null(await ScalarAsync<string?>("SELECT to_regclass('public.restore_probe')::text"));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(Path.Combine(Media, "0195", "a1", "1200.webp")));
        Assert.False(File.Exists(Path.Combine(Media, "later.webp")));
        // The API works on the restored database.
        using var client = factory.CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/v1/catalog/categories?locale=fa")).StatusCode);
    }

    [Fact]
    public async Task A_damaged_set_is_refused_and_the_database_stays()
    {
        if (!Runs)
            return;
        await ReadyAsync();
        Directory.CreateDirectory(Media);
        var backup = await RunAsync("backup/backup.sh", "manual");
        Assert.True(backup.ExitCode == 0, backup.ToString());
        await File.AppendAllTextAsync(Path.Combine(Backups, backup.LastLine, "database.dump"), "x");
        await ExecuteAsync("CREATE TABLE IF NOT EXISTS damaged_probe (id int)");

        var verify = await RunAsync("backup/verify.sh", backup.LastLine);
        var restore = await RunAsync("backup/restore.sh", "--replace", backup.LastLine);
        var unconfirmed = await RunAsync("backup/restore.sh", backup.LastLine);

        Assert.NotEqual(0, verify.ExitCode);
        Assert.Contains("checksums", verify.Error, StringComparison.Ordinal);
        Assert.NotEqual(0, restore.ExitCode);
        Assert.NotEqual(0, unconfirmed.ExitCode);
        Assert.Equal("damaged_probe", await ScalarAsync<string?>("SELECT to_regclass('public.damaged_probe')::text"));
        await ExecuteAsync("DROP TABLE damaged_probe");
    }

    [Fact]
    public async Task Old_sets_are_removed_but_the_newest_always_stay()
    {
        if (!Runs)
            return;
        await ReadyAsync();
        Directory.CreateDirectory(Media);
        string[] old = ["20200101-013000-scheduled", "20200102-013000-scheduled", "20200103-013000-pre-update", "20200104-013000-scheduled"];
        foreach (var name in old)
            Directory.CreateDirectory(Path.Combine(Backups, name));
        var partial = Directory.CreateDirectory(Path.Combine(Backups, ".20200105-013000-scheduled.partial"));
        Directory.SetLastWriteTimeUtc(partial.FullName, DateTime.UtcNow.AddDays(-2));
        var fresh = Directory.CreateDirectory(Path.Combine(Backups, ".20991231-013000-scheduled.partial"));

        var backup = await RunAsync("backup/backup.sh", ["scheduled"], new() { ["BACKUP_KEEP_DAYS"] = "1", ["BACKUP_VERIFY"] = "false" });

        Assert.True(backup.ExitCode == 0, backup.ToString());
        Assert.Equal([backup.LastLine, "20200104-013000-scheduled", "20200103-013000-pre-update"],
            Directory.GetDirectories(Backups).Select(d => Path.GetFileName(d)).Where(n => !n.StartsWith('.')).OrderDescending(StringComparer.Ordinal));
        Assert.False(Directory.Exists(partial.FullName), "An interrupted run's leftovers go after a day.");
        Assert.True(Directory.Exists(fresh.FullName), "A run that may still be going is left alone.");
    }

    [Fact]
    public async Task The_schedule_backs_up_at_start_when_the_last_backup_is_old_and_reports_health()
    {
        if (!Runs)
            return;
        await ReadyAsync();
        Directory.CreateDirectory(Media);

        var before = await RunAsync("backup/healthy.sh");
        var badTime = await RunAsync("backup/schedule.sh", [], new() { ["BACKUP_TIME"] = "25:00" });
        var schedule = await RunAsync("backup/schedule.sh", [], new() { ["BACKUP_TIME"] = "01:30", ["BACKUP_MAX_RUNS"] = "1" });
        var after = await RunAsync("backup/healthy.sh");
        var list = await RunAsync("backup/list.sh");

        Assert.NotEqual(0, before.ExitCode);
        Assert.NotEqual(0, badTime.ExitCode);
        Assert.True(schedule.ExitCode == 0, schedule.ToString());
        Assert.Single(Directory.GetDirectories(Backups), d => Path.GetFileName(d).EndsWith("-scheduled", StringComparison.Ordinal));
        Assert.True(after.ExitCode == 0, after.ToString());
        Assert.Matches(@"^\d{8}-\d{6}-scheduled\t\d+ KB\t\d{14}_\w+\t0 media files\n$", list.Output);
    }

    private string Database => new NpgsqlConnectionStringBuilder(factory.ConnectionString).Database!;

    private async Task ReadyAsync()
    {
        using var client = factory.CreateClient();
        (await client.GetAsync("/health/ready")).EnsureSuccessStatusCode();
    }

    private Task<ScriptResult> RunAsync(string script, params string[] arguments) => RunAsync(script, arguments, []);

    private Task<ScriptResult> RunAsync(string script, string[] arguments, Dictionary<string, string> extra)
    {
        var connection = new NpgsqlConnectionStringBuilder(factory.ConnectionString);
        var environment = new Dictionary<string, string>
        {
            ["PGHOST"] = connection.Host!,
            ["PGPORT"] = connection.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PGUSER"] = connection.Username!,
            ["PGPASSWORD"] = connection.Password ?? "",
            ["PGDATABASE"] = connection.Database!,
            ["PGMAINTENANCE_DB"] = factory.MaintenanceDatabase,
            ["BACKUP_DIR"] = ShellScripts.Slashes(Backups),
            ["MEDIA_DIR"] = ShellScripts.Slashes(Media),
        };
        foreach (var (key, value) in extra)
            environment[key] = value;
        return ShellScripts.RunAsync(script, arguments, environment);
    }

    private static async Task<Dictionary<string, string>> ManifestAsync(string set) =>
        (await File.ReadAllLinesAsync(Path.Combine(set, "manifest.txt")))
        .Select(line => line.Split('=', 2))
        .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<bool> DatabaseExistsAsync(string name)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        command.Parameters.AddWithValue("name", name);
        return await command.ExecuteScalarAsync() is not null;
    }

    [GeneratedRegex(@"^\d{8}-\d{6}-manual$")]
    private static partial Regex SetName();
}
