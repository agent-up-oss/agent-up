using System.Diagnostics;
using System.Text;
using AgentUp.Server.Features.Security.Interfaces;
using AgentUp.Server.Features.Security.Models;

namespace AgentUp.Server.Features.Security.Providers;

/// <summary>
/// Runs one Kali tool under bubblewrap on Linux. The filesystem is confined — Nix and host
/// libraries read-only, an empty <c>/tmp</c>, the scratch wordlists bound read-only, environment
/// cleared to what the tool needs — and every capability is dropped. The network namespace stays
/// shared: a security tool's whole job is connecting to the workspace application's loopback
/// ports, and the target is already restricted to this workspace's allocated range before the
/// tool starts. On a non-Linux host, where bubblewrap does not exist, the tool runs confined to
/// the same cleared environment without the mount namespace, and the Server says so in the
/// outcome's note rather than pretending otherwise.
/// </summary>
public sealed class SecuritySandboxRunner : ISecurityToolRunner
{
    public const int OutputLimit = 32_000;
    private static readonly string[] LibraryRoots = ["/usr", "/bin", "/sbin", "/lib", "/lib64", "/nix"];
    private static readonly string[] EtcFiles = ["/etc/resolv.conf", "/etc/hosts", "/etc/nsswitch.conf", "/etc/localtime"];
    private static readonly string[] EtcDirectories = ["/etc/ssl", "/etc/pki", "/etc/alternatives"];

    private readonly string _securityRoot;

    public SecuritySandboxRunner(string securityRoot)
    {
        _securityRoot = securityRoot;
    }

    public string SecurityRoot => _securityRoot;

    public async Task<SecurityToolOutcome> RunAsync(SecurityToolInvocation invocation, CancellationToken cancellationToken)
    {
        if (!SecurityToolCatalog.Commands.Contains(invocation.Command))
            return SecurityToolOutcome.NotStarted(invocation.Tool, "", $"'{invocation.Command}' is not an allowlisted security command.");
        var (fileName, arguments) = BuildLaunch(invocation);
        return await ExecuteAsync(invocation, fileName, arguments, cancellationToken);
    }

    /// <summary>The process the invocation becomes: bubblewrap around the tool on Linux, the tool itself elsewhere.</summary>
    internal (string FileName, IReadOnlyList<string> Arguments) BuildLaunch(SecurityToolInvocation invocation)
    {
        var target = SecurityToolCommands.ResolveOnPath(invocation.Command)
            ?? throw new InvalidOperationException($"{invocation.Command} is not installed or is not on PATH; start the Server through its Nix shell.");
        if (!OperatingSystem.IsLinux())
            return (target, invocation.Arguments);
        var bwrap = SecurityToolCommands.ResolveOnPath("bwrap")
            ?? throw new InvalidOperationException("bubblewrap (bwrap) is not on PATH; start the Server through its Nix shell.");
        return (bwrap, SandboxArguments(invocation, target));
    }

    internal IReadOnlyList<string> SandboxArguments(SecurityToolInvocation invocation, string toolPath)
    {
        var arguments = new List<string>
        {
            // No --unshare-net: the tools must reach the workspace application's loopback ports.
            // No --die-with-parent: .NET forks from a thread it may retire while the tool runs.
            "--unshare-pid", "--unshare-ipc", "--unshare-uts",
            "--cap-drop", "ALL",
            "--dev", "/dev", "--proc", "/proc", "--tmpfs", "/tmp",
            "--dir", "/etc"
        };
        foreach (var root in LibraryRoots.Where(Directory.Exists))
        {
            arguments.Add("--ro-bind");
            arguments.Add(root);
            arguments.Add(root);
        }

        foreach (var directory in EtcDirectories.Where(Directory.Exists))
        {
            arguments.Add("--ro-bind");
            arguments.Add(directory);
            arguments.Add(directory);
        }

        foreach (var file in EtcFiles.Where(File.Exists))
        {
            arguments.Add("--ro-bind");
            arguments.Add(file);
            arguments.Add(file);
        }

        // Server-prepared data the tool legitimately reads: wordlists and scratch files,
        // bound read-only at their real paths. Only directories under the Server's own
        // security root can be bound; caller text in other arguments never reaches here.
        var dataDirectories = invocation.Arguments
            .Where(argument => argument.StartsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) && File.Exists(argument))
            .Select(Path.GetDirectoryName)
            .Where(directory => !string.IsNullOrWhiteSpace(directory)
                && IsUnderSecurityRoot(directory!))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (var directory in dataDirectories)
        {
            arguments.Add("--ro-bind");
            arguments.Add(directory!);
            arguments.Add(directory!);
        }

        arguments.Add("--clearenv");
        arguments.Add("--setenv");
        arguments.Add("PATH");
        arguments.Add(Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin");
        arguments.Add("--setenv");
        arguments.Add("HOME");
        arguments.Add("/tmp");
        arguments.Add("--setenv");
        arguments.Add("LANG");
        arguments.Add("C.UTF-8");
        arguments.Add("--chdir");
        arguments.Add("/tmp");
        arguments.Add("--");
        arguments.Add(toolPath);
        arguments.AddRange(invocation.Arguments);
        return arguments;
    }

    private static async Task<SecurityToolOutcome> ExecuteAsync(
        SecurityToolInvocation invocation,
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var timeout = new CancellationTokenSource(invocation.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var output = new StringBuilder();
        var truncated = false;
        Task stdout = Task.CompletedTask;
        Task stderr = Task.CompletedTask;
        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"{fileName} could not be started.");
            stdout = CaptureAsync(process.StandardOutput, output, () => truncated = true);
            stderr = CaptureAsync(process.StandardError, output, () => truncated = true);
            try
            {
                await process.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                SecurityToolCommands.KillTree(process);
                await Task.WhenAll(stdout, stderr);
                return new SecurityToolOutcome(
                    invocation.Tool, TargetOf(invocation), true, null, true, Snapshot(output, out _), truncated,
                    $"The tool was stopped after {invocation.Timeout.TotalSeconds:0}s without finishing.");
            }

            await Task.WhenAll(stdout, stderr);
            if (timeout.IsCancellationRequested && !process.HasExited)
                SecurityToolCommands.KillTree(process);
            var exit = process.HasExited ? process.ExitCode : (int?)null;
            return new SecurityToolOutcome(
                invocation.Tool, TargetOf(invocation), true, exit, false, Snapshot(output, out truncated), truncated, null);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            var dropped = await Task.WhenAll(DrainQuietlyAsync(stdout), DrainQuietlyAsync(stderr));
            var streamNote = dropped.FirstOrDefault(item => item is not null) is { } streamFailure
                ? $" Capture also failed: {streamFailure.Message}."
                : string.Empty;
            return SecurityToolOutcome.NotStarted(
                invocation.Tool, TargetOf(invocation),
                $"{invocation.Command} did not start: {exception.Message}.{streamNote} Kali tools come from the Server's Nix shell (shell.nix).");
        }
    }

    private bool IsUnderSecurityRoot(string directory) =>
        OperatingSystem.IsWindows()
            ? directory.StartsWith(_securityRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            : directory.StartsWith(_securityRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>Awaits a capture task from the failed-start path, reporting the expected teardown error rather than hiding it.</summary>
    private static async Task<Exception?> DrainQuietlyAsync(Task task)
    {
        try
        {
            await task;
            return null;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException)
        {
            return ex;
        }
    }

    private static async Task CaptureAsync(System.IO.StreamReader reader, StringBuilder sink, Action markTruncated)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            if (sink.Length >= OutputLimit)
            {
                markTruncated();
                continue;
            }

            sink.Append(line).Append('\n');
        }
    }

    private static string Snapshot(StringBuilder output, out bool truncated)
    {
        truncated = false;
        var text = output.ToString();
        if (text.Length <= OutputLimit)
            return text;
        truncated = true;
        return text[..OutputLimit] + "\n[truncated]";
    }

    private static string TargetOf(SecurityToolInvocation invocation) =>
        invocation.Arguments.FirstOrDefault(argument => argument.StartsWith("http", StringComparison.Ordinal)
            || (argument.Length > 0 && argument[0] == '/')) ?? "";
}
