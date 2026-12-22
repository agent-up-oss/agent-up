using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using AgentUp.Server.Features.Agents.Interfaces;

namespace AgentUp.Server.Features.Agents.Providers;

/// <summary>
/// Runs <c>nix-shell</c> once on the host and keeps what it sets. The sandbox has no network and
/// a read-only store, so a shell first evaluated in there could neither fetch nixpkgs nor build.
/// </summary>
public sealed class AgentNixShellProvider(string executable = "nix-shell") : IAgentNixShell
{
    private const string Store = "/nix/store/";

    /// <summary>
    /// What the generated shell sets. Its other variables are the Server's own, secrets included,
    /// or Nix build plumbing.
    /// </summary>
    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal)
    {
        "PATH", "LD_LIBRARY_PATH", "DOTNET_ROOT", "DOTNET_HOST_PATH",
        "DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER", "DOTNET_MULTILEVEL_LOOKUP"
    };

    private readonly ConcurrentDictionary<(string Expression, string? Path), IReadOnlyDictionary<string, string>> _resolved = new();

    public async Task<IReadOnlyDictionary<string, string>> ResolveAsync(string shell, string? path, CancellationToken cancellationToken)
    {
        var key = (await File.ReadAllTextAsync(shell, cancellationToken), path);
        if (_resolved.TryGetValue(key, out var known) && StillInStore(known))
            return known;
        var output = await RunAsync(shell, path, cancellationToken);
        return _resolved[key] = Parse(output);
    }

    internal static IReadOnlyDictionary<string, string> Parse(string output) =>
        output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('=', 2))
            .Where(parts => parts.Length == 2 && Kept.Contains(parts[0]))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

    /// <summary>Garbage collection may have removed a shell resolved earlier.</summary>
    private static bool StillInStore(IReadOnlyDictionary<string, string> environment) =>
        environment.GetValueOrDefault("PATH", "")
            .Split(Path.PathSeparator)
            .Where(entry => entry.StartsWith(Store, StringComparison.Ordinal))
            .All(Directory.Exists);

    private async Task<string> RunAsync(string shell, string? path, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(executable)
        {
            ArgumentList = { shell, "--run", "env -0" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (path is not null)
            start.Environment["PATH"] = path;
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("Could not start nix-shell to deliver the agent's tools.", exception);
        }

        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode == 0)
                return await output;
            throw new InvalidOperationException($"Nix could not deliver the agent's tools: {Tail(await error)}");
        }
        catch (OperationCanceledException) when (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static string Tail(string text) => text.Length <= 1000 ? text.Trim() : text[^1000..].Trim();
}
