using OnlineShop.IntegrationTests.TestSupport;

namespace OnlineShop.IntegrationTests.Deploy;

/// <summary>
/// deploy/update.sh and deploy/restore.sh against a stand-in <c>docker</c> command that logs its arguments and answers
/// like Docker would (no Docker needed): the order of the steps, the rollback hint and the image swap of a restore.
/// Only with <c>IntegrationTests:DeployScripts</c> (see <see cref="ShellScripts"/>).
/// </summary>
public sealed class UpdateScriptTests : IDisposable
{
    private const string PreUpdate = "20261217-103000-pre-update";

    // Answers by the arguments; STUB_* variables make a step fail.
    private const string Stub = """
        #!/bin/sh
        echo "$*" >>"$DOCKER_LOG"
        case "$*" in
          *" ps -q api") echo cid-api ;;
          *" ps -q web") echo cid-web ;;
          "inspect --format {{.Image}} cid-api") echo sha256:old-api ;;
          "inspect --format {{.Image}} cid-web") echo sha256:old-web ;;
          *"backup.sh pre-update")
            [ -n "${STUB_BACKUP_FAIL:-}" ] && exit 1
            echo "a log line"; echo 20261217-103000-pre-update ;;
          *"cat /backups/20261217-103000-pre-update/manifest.txt")
            printf 'name=20261217-103000-pre-update\nimages=api=sha256:old-api;web=sha256:old-web;\n' ;;
          *"cat /backups/"*) exit 1 ;;
          *" pull api web") exit "${STUB_PULL_EXIT:-0}" ;;
          *" exec -T web wget "*) exit "${STUB_READY_EXIT:-0}" ;;
          # Like "docker compose config": services sorted, nested keys deeper; db's image must never be picked.
          *" config")
            cat <<'YAML'
        name: shop-a
        services:
          api:
            depends_on:
              db:
                condition: service_healthy
            image: registry/onlineshop-api:1.1
          backup:
            image: postgres:18-alpine
          db:
            image: postgres:18-alpine
          web:
            depends_on:
              api:
                condition: service_started
            image: registry/onlineshop-web:1.1
        volumes:
          db-data:
            name: shop-a_db-data
        YAML
            ;;
        esac
        exit 0
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("os-update-").FullName;

    public UpdateScriptTests()
    {
        var docker = Path.Combine(_root, "docker");
        File.WriteAllText(docker, Stub.Replace("\r", "", StringComparison.Ordinal) + "\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(docker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(ShopA, "COMPOSE_PROJECT_NAME=shop-a\nSITE_URL=https://a.example\n");
        File.WriteAllText(ShopB, "COMPOSE_PROJECT_NAME=\"shop-b\"\r\n");
    }

    private string ShopA => ShellScripts.Slashes(Path.Combine(_root, "a.env"));

    private string ShopB => ShellScripts.Slashes(Path.Combine(_root, "b.env"));

    private string Log => Path.Combine(_root, "docker.log");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task An_update_backs_up_with_the_running_images_then_pulls_starts_and_waits_for_each_shop()
    {
        if (!ShellScripts.Enabled)
            return;

        var update = await RunAsync("update.sh", [ShopA, ShopB]);

        Assert.True(update.ExitCode == 0, update.ToString());
        var calls = await CallsAsync();
        Assert.Equal(2, calls.Count(c => c.Contains("backup.sh pre-update", StringComparison.Ordinal)));
        Assert.All(calls.Where(c => c.StartsWith("compose", StringComparison.Ordinal) && c.Contains(ShopA, StringComparison.Ordinal)),
            c => Assert.Contains("-p shop-a ", c, StringComparison.Ordinal));
        Assert.Contains(calls, c => c.Contains($"--env-file {ShopB} -p shop-b ", StringComparison.Ordinal));
        var shopA = calls.Where(c => !c.StartsWith("compose", StringComparison.Ordinal) || c.Contains(ShopA, StringComparison.Ordinal)).ToList();
        Assert.Equal(
        [
            "ps -q api", "inspect --format {{.Image}} cid-api", "ps -q web", "inspect --format {{.Image}} cid-web",
            "run --rm -T -e BACKUP_IMAGES=api=sha256:old-api;web=sha256:old-web; backup sh /scripts/backup.sh pre-update",
            "pull api web", "up -d --remove-orphans", "exec -T web wget -q -O /dev/null http://api:8080/health/ready",
        ], shopA.Take(8).Select(Step));
    }

    [Fact]
    public async Task With_build_the_images_are_built_instead_of_pulled()
    {
        if (!ShellScripts.Enabled)
            return;

        var update = await RunAsync("update.sh", ["--build", ShopA]);

        Assert.True(update.ExitCode == 0, update.ToString());
        var calls = (await CallsAsync()).Select(Step).ToList();
        Assert.Contains("build api web", calls);
        Assert.DoesNotContain("pull api web", calls);
    }

    [Fact]
    public async Task A_shop_that_does_not_come_up_stops_the_update_and_names_its_rollback()
    {
        if (!ShellScripts.Enabled)
            return;

        var update = await RunAsync("update.sh", [ShopA, ShopB], new() { ["STUB_READY_EXIT"] = "1" });

        Assert.Equal(1, update.ExitCode);
        Assert.Contains($"deploy/restore.sh --env-file {ShopA} {PreUpdate}", update.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(await CallsAsync(), c => c.Contains(ShopB, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_backup_or_pull_changes_nothing_after_it()
    {
        if (!ShellScripts.Enabled)
            return;

        var backup = await RunAsync("update.sh", [ShopA], new() { ["STUB_BACKUP_FAIL"] = "1" });
        var backupCalls = (await CallsAsync()).Select(Step).ToList();
        File.Delete(Log);
        var pull = await RunAsync("update.sh", [ShopA], new() { ["STUB_PULL_EXIT"] = "1" });
        var pullCalls = (await CallsAsync()).Select(Step).ToList();

        Assert.Equal(1, backup.ExitCode);
        Assert.Contains("nothing was changed", backup.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("pull api web", backupCalls);
        Assert.Equal(1, pull.ExitCode);
        Assert.Contains(PreUpdate, pull.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("up -d --remove-orphans", pullCalls);
    }

    [Fact]
    public async Task A_restore_stops_the_shop_restores_and_starts_the_images_of_the_set_again()
    {
        if (!ShellScripts.Enabled)
            return;

        var restore = await RunAsync("restore.sh", ["--env-file", ShopA, "--yes", PreUpdate]);

        Assert.True(restore.ExitCode == 0, restore.ToString());
        Assert.Equal(
        [
            $"run --rm -T backup cat /backups/{PreUpdate}/manifest.txt", "stop api web",
            $"run --rm -T backup sh /scripts/restore.sh --replace {PreUpdate}",
            "image inspect sha256:old-api", "config", "image tag sha256:old-api registry/onlineshop-api:1.1",
            "image inspect sha256:old-web", "config", "image tag sha256:old-web registry/onlineshop-web:1.1",
            "up -d", "exec -T web wget -q -O /dev/null http://api:8080/health/ready",
        ], (await CallsAsync()).Select(Step));
    }

    [Fact]
    public async Task A_restore_asks_for_the_set_name_and_refuses_unknown_sets()
    {
        if (!ShellScripts.Enabled)
            return;

        var wrongAnswer = await RunAsync("restore.sh", ["--env-file", ShopA, PreUpdate], input: "yes\n");
        var unknown = await RunAsync("restore.sh", ["--env-file", ShopA, "--yes", "20200101-000000-manual"]);
        var notAName = await RunAsync("restore.sh", ["--env-file", ShopA, "--yes", "../etc"]);
        var confirmed = await RunAsync("restore.sh", ["--env-file", ShopA, PreUpdate], input: PreUpdate + "\n");

        Assert.Equal(1, wrongAnswer.ExitCode);
        Assert.Equal(1, unknown.ExitCode);
        Assert.Equal(1, notAName.ExitCode);
        Assert.True(confirmed.ExitCode == 0, confirmed.ToString());
        Assert.Single(await CallsAsync(), c => Step(c) == "stop api web");
    }

    /// <summary>A call without the compose file, env file and project arguments.</summary>
    private static string Step(string call)
    {
        if (!call.StartsWith("compose ", StringComparison.Ordinal))
            return call;
        var words = call.Split(' ').ToList();
        foreach (var option in new[] { "-f", "--env-file", "-p" })
        {
            var at = words.IndexOf(option);
            if (at >= 0)
                words.RemoveRange(at, 2);
        }
        return string.Join(' ', words.Skip(1));
    }

    private async Task<string[]> CallsAsync() =>
        File.Exists(Log) ? (await File.ReadAllLinesAsync(Log)).Where(l => l.Length > 0).ToArray() : [];

    private Task<ScriptResult> RunAsync(string script, string[] arguments, Dictionary<string, string>? extra = null, string? input = null)
    {
        var environment = new Dictionary<string, string>
        {
            ["PATH"] = ShellScripts.Slashes(_root) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            ["DOCKER_LOG"] = ShellScripts.Slashes(Log),
            ["UPDATE_WAIT_SECONDS"] = "0",
            ["UPDATE_POLL_SECONDS"] = "0",
        };
        foreach (var (key, value) in extra ?? [])
            environment[key] = value;
        return ShellScripts.RunAsync(script, arguments, environment, input);
    }
}
