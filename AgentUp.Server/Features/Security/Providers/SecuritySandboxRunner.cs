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
/// tool starts. On a non-Linux host, where bubblewrap does not exist, the tool runs with the
/// same cleared environment but without the mount namespace, and the Server says so in the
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
            return SecurityToolOutcome.NotStarted(invocation.Tool, invocation.Target, $"'{invocation.Command}' is not an allowlisted security command.");
        var (fileName, arguments) = BuildLaunch(invocation);
        return await ExecuteAsync(invocation, BuildStartInfo(fileName, arguments), cancellationToken);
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

    /// <summary>
    /// The launch record for one resolved command. The environment is cleared to the same
    /// three values bubblewrap is given, so the non-Linux fallback — where there is no
    /// <c>--clearenv</c> — never hands the Server's connection credentials to a scanner.
    /// </summary>
    internal static ProcessStartInfo BuildStartInfo(string fileName, IReadOnlyList<string> arguments)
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
        startInfo.Environment.Clear();
        startInfo.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
        startInfo.Environment["HOME"] = "/tmp";
        startInfo.Environment["LANG"] = "C.UTF-8";
        return startInfo;
    }

    internal static async Task<SecurityToolOutcome> ExecuteAsync(
        SecurityToolInvocation invocation,
        ProcessStartInfo startInfo,
        CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(invocation.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var output = new StringBuilder();
        var truncated = false;
        Task stdout = Task.CompletedTask;
        Task stderr = Task.CompletedTask;
        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"{startInfo.FileName} could not be started.");
            stdout = CaptureAsync(process.StandardOutput, output, () => truncated = true);
            stderr = CaptureAsync(process.StandardError, output, () => truncated = true);
            try
            {
                await process.WaitForExitAsync(linked.Token);
            }
            catch (OperationCanceledException)
            {
                // Either the run budget expired or the caller gave up. In both cases the tool
                // is still running, so the whole tree is terminated and the captures drained
                // before the process handle goes away.
                SecurityToolCommands.KillTree(process);
                await Task.WhenAll(stdout, stderr);
                var timedOut = timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
                return new SecurityToolOutcome(
                    invocation.Tool, invocation.Target, true, null, timedOut, Finalize(output, truncated), truncated,
                    timedOut
                        ? $"The tool was stopped after {invocation.Timeout.TotalSeconds:0}s without finishing."
                        : "The call was cancelled; the running tool was terminated.");
            }

            await Task.WhenAll(stdout, stderr);
            var exit = process.HasExited ? process.ExitCode : (int?)null;
            return new SecurityToolOutcome(
                invocation.Tool, invocation.Target, true, exit, false, Finalize(output, truncated), truncated, null);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            var dropped = await Task.WhenAll(DrainQuietlyAsync(stdout), DrainQuietlyAsync(stderr));
            var streamNote = dropped.FirstOrDefault(item => item is not null) is { } streamFailure
                ? $" Capture also failed: {streamFailure.Message}."
                : string.Empty;
            return SecurityToolOutcome.NotStarted(
                invocation.Tool, invocation.Target,
                $"{startInfo.FileName} did not start: {exception.Message}.{streamNote} Kali tools come from the Server's Nix shell (shell.nix).");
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

    /// <summary>
    /// Copies at most <see cref="OutputLimit"/> characters out of the stream in bounded blocks,
    /// so one endless line cannot grow the buffer past the cap before the limit is checked.
    /// The shared buffer is locked: stdout and stderr append to it concurrently.
    /// </summary>
    internal static async Task CaptureAsync(System.IO.StreamReader reader, StringBuilder sink, Action markTruncated)
    {
        var block = new char[8192];
        while (await reader.ReadBlockAsync(block.AsMemory()) is var read && read > 0)
        {
            lock (sink)
            {
                var take = Math.Min(read, Math.Max(0, OutputLimit - sink.Length));
                if (take > 0)
                    sink.Append(block.AsSpan(0, take));
                if (take < read)
                    markTruncated();
            }
        }
    }

    internal static string Finalize(StringBuilder output, bool truncatedAlready)
    {
        var text = output.ToString();
        if (!truncatedAlready && text.Length <= OutputLimit)
            return text;
        return text[..Math.Min(text.Length, OutputLimit)] + "\n[truncated]";
    }
}
