using System.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace OnlineShop.IntegrationTests.TestSupport;

/// <summary>
/// Runs the deployment scripts (deploy/*.sh) with bash. Only when <c>IntegrationTests:DeployScripts</c> is true: the
/// scripts need bash, tar, sha256sum and (for the backups) the PostgreSQL 18 client tools on the PATH.
/// <c>IntegrationTests:Bash</c> names bash when "bash" would find another one (Windows: Git's usr/bin/bash.exe, not WSL's).
/// </summary>
public static class ShellScripts
{
    private static readonly IConfiguration Settings = new ConfigurationBuilder()
        .AddUserSecrets<ApiFactory>(optional: true)
        .AddEnvironmentVariables()
        .Build();

    public static bool Enabled => bool.TryParse(Settings["IntegrationTests:DeployScripts"], out var on) && on;

    private static string Bash => Settings["IntegrationTests:Bash"] is { Length: > 0 } bash ? bash : "bash";

    /// <summary>The repository's deploy folder (forward slashes, which bash understands on Windows too).</summary>
    public static string DeployDir { get; } = Slashes(FindDeployDir());

    public static string Slashes(string path) => path.Replace('\\', '/');

    public static async Task<ScriptResult> RunAsync(string script, IEnumerable<string> arguments,
        IReadOnlyDictionary<string, string> environment, string? input = null)
    {
        var start = new ProcessStartInfo(Bash)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add($"{DeployDir}/{script}");
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        foreach (var (key, value) in environment)
            start.Environment[key] = value;

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {Bash}.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(input ?? "");
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await process.WaitForExitAsync(timeout.Token);
        return new ScriptResult(process.ExitCode, (await output).Replace("\r", "", StringComparison.Ordinal),
            (await error).Replace("\r", "", StringComparison.Ordinal));
    }

    private static string FindDeployDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "deploy", "docker-compose.yml")))
                return Path.Combine(dir.FullName, "deploy");
        }
        throw new InvalidOperationException("The deploy folder was not found above the test assembly.");
    }
}

/// <summary>What a script did: its exit code and output (line ends without CR).</summary>
public sealed record ScriptResult(int ExitCode, string Output, string Error)
{
    public string LastLine => Output.TrimEnd('\n').Split('\n')[^1];

    public override string ToString() => $"exit {ExitCode}\n--- stdout\n{Output}\n--- stderr\n{Error}";
}
