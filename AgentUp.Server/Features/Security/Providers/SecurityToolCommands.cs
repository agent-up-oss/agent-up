using System.Diagnostics;

namespace AgentUp.Server.Features.Security.Providers;

/// <summary>
/// Path lookup and teardown for the allowlisted security commands. The resolved path is a
/// symlink kept as-is: exec'ing the link target instead of the wrapper would skip the
/// interpreter and library paths Nix bakes into the wrapper.
/// </summary>
public static class SecurityToolCommands
{
    public static string? ResolveOnPath(string command, string? path = null)
    {
        if (!SecurityToolCatalog.Commands.Contains(command) && command != "bwrap")
            return null;
        var search = path ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var separator = OperatingSystem.IsWindows() ? ';' : ':';
        foreach (var directory in search.Split(separator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in OperatingSystem.IsWindows()
                         ? new[] { command + ".exe", command + ".bat", command + ".cmd", command }
                         : new[] { command })
            {
                var candidate = Path.Join(directory, name);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return null;
    }

    public static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Debug.WriteLine($"security tool tree could not be killed: {ex.Message}");
        }
    }
}
