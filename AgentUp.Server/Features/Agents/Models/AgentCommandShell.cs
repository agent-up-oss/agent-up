namespace AgentUp.Server.Features.Agents.Models;

/// <summary>
/// The shell a coding agent runs its commands through. An agent's own process holds the answers
/// to its permission requests, its model key and its MCP credential, and a command it runs must
/// not be able to take them. Each command therefore gets a second sandbox inside the agent's:
/// its own processes, its own network with nothing in it, and an environment and home that never
/// held a credential.
/// </summary>
/// <param name="Bubblewrap">The bubblewrap executable, as mounted in the agent's sandbox.</param>
/// <param name="Bash">The shell that interprets the command.</param>
/// <param name="Mounts">Everything a command sees. The agent's home and the Server socket are not in it.</param>
/// <param name="Hidden">Directories inside a mount that a command finds empty. Leaving a mount out does not hide what a wider one contains.</param>
/// <param name="Certificates">Certificate directories, read-only.</param>
/// <param name="CommandHome">The home commands share, separate from the agent's.</param>
/// <param name="Environment">The complete environment of a command.</param>
/// <param name="FreshProc">
/// False when the Server runs as root: the kernel then refuses a second <c>/proc</c>. Commands
/// still cannot read another process there, because it belongs to a parent user namespace.
/// </param>
public sealed record AgentCommandShell(
    string Bubblewrap,
    string Bash,
    IReadOnlyList<AgentSandboxMount> Mounts,
    IReadOnlyList<string> Hidden,
    IReadOnlyList<string> Certificates,
    string CommandHome,
    IReadOnlyDictionary<string, string> Environment,
    bool FreshProc)
{
    /// <summary>Where the agent's sandbox keeps the commands' <c>/tmp</c>; the agent's own stays its own.</summary>
    public const string Temporary = "/tmp/agent-up-commands";

    /// <summary>The variables a command may take from the agent's launch. None of them is a credential.</summary>
    private static readonly HashSet<string> Passed = new(StringComparer.Ordinal)
    {
        "PATH", "LD_LIBRARY_PATH", "LANG", "LC_ALL", "LC_CTYPE", "LOCALE_ARCHIVE", "TZ", "TERM", "USER", "LOGNAME",
        "SSL_CERT_FILE", "NIX_SSL_CERT_FILE", "NODE_EXTRA_CA_CERTS", "NIX_PATH", "NIX_CONF_DIR",
        "DOTNET_ROOT", "DOTNET_HOST_PATH", "DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER", "DOTNET_MULTILEVEL_LOOKUP"
    };

    public static IReadOnlyDictionary<string, string> CommandEnvironment(IReadOnlyDictionary<string, string> agent, string home) =>
        new Dictionary<string, string>(agent.Where(pair => Passed.Contains(pair.Key)), StringComparer.Ordinal)
        {
            ["HOME"] = home,
            ["TMPDIR"] = "/tmp",
            // Nobody can answer a prompt or leave a pager.
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_PAGER"] = "cat",
            ["PAGER"] = "cat"
        };

    /// <summary>
    /// The script the agent runs as <c>shell -c command</c>. <c>exec -c</c> starts bubblewrap with
    /// an empty environment: its supervisor process lives inside the command's sandbox, where the
    /// command can read the environment it was started with.
    /// </summary>
    public string Script()
    {
        string[] arguments =
        [
            Bubblewrap,
            "--unshare-user", "--unshare-pid", "--unshare-ipc", "--unshare-uts", "--unshare-net",
            "--cap-drop", "ALL",
            "--dev", "/dev",
            .. FreshProc ? new[] { "--proc", "/proc" } : ["--ro-bind", "/proc", "/proc"],
            "--bind", Temporary, "/tmp",
            "--dir", "/etc",
            .. Certificates.SelectMany(path => new[] { "--ro-bind", path, path }),
            .. Mounts.SelectMany(mount => new[] { mount.Writable ? "--bind" : "--ro-bind", mount.Path, mount.Path }),
            .. Hidden.SelectMany(path => new[] { "--tmpfs", path }),
            "--bind", CommandHome, CommandHome,
            "--clearenv",
            .. Environment.OrderBy(pair => pair.Key, StringComparer.Ordinal).SelectMany(pair => new[] { "--setenv", pair.Key, pair.Value })
        ];
        return $"#!{Bash}\nexec -c {string.Join(' ', arguments.Select(Quote))} --chdir \"$PWD\" -- {Quote(Bash)} \"$@\"\n";
    }

    private static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
