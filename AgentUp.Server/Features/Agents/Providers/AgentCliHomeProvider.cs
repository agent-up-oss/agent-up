using System.Security.Cryptography;
using System.Text;

namespace AgentUp.Server.Features.Agents.Providers;

public sealed class AgentCliHomeProvider
{
    public AgentCliHomeProvider(string dataDirectory)
    {
        var root = Path.GetFullPath(dataDirectory);
        var home = Path.GetFullPath(Path.Join(root, "agent-cli-home"));
        if (!IsUnderRoot(root, home))
            throw new InvalidOperationException("The agent CLI home must stay under the Server data directory.");
        HomePath = home;
    }

    public string HomePath { get; }

    private string CommandRoot => Path.Join(Path.GetDirectoryName(HomePath)!, "agent-commands");

    public void Ensure() => Directory.CreateDirectory(HomePath);

    /// <summary>
    /// A HOME directory for one workspace's ACP process and its subscription login. Session
    /// transcripts and credentials stay here so one workspace cannot read another.
    /// </summary>
    public string WorkspaceHome(string worktree)
    {
        var home = Path.GetFullPath(Path.Join(HomePath, "workspaces", WorkspaceId(worktree)));
        if (!IsUnderRoot(HomePath, home))
            throw new InvalidOperationException("A workspace agent home must stay under the agent CLI home.");
        return home;
    }

    /// <summary>
    /// The HOME the workspace's agent runs its commands with. It is a different directory from
    /// <see cref="WorkspaceHome"/>, which holds the agent's credentials, settings and saved approvals.
    /// </summary>
    public string EnsureCommandHome(string worktree)
    {
        var home = Path.Join(CommandRoot, WorkspaceId(worktree), "home");
        Directory.CreateDirectory(home);
        return home;
    }

    /// <summary>
    /// The workspace's directory for what the Server writes and its agent only reads. The agent's
    /// sandbox mounts it read-only.
    /// </summary>
    public string EnsureCommandTools(string worktree)
    {
        var tools = Path.Join(CommandRoot, WorkspaceId(worktree), "tools");
        Directory.CreateDirectory(tools);
        return tools;
    }

    public string EnsureWorkspaceHome(string worktree)
    {
        var home = WorkspaceHome(worktree);
        Directory.CreateDirectory(home);
        var token = Path.Join(HomePath, ".claude-oauth-token");
        var copy = Path.Join(home, ".claude-oauth-token");
        if (File.Exists(token) && !File.Exists(copy))
            File.Copy(token, copy);
        return home;
    }

    private static string WorkspaceId(string worktree) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(worktree))))[..16].ToLowerInvariant();

    internal static bool IsUnderRoot(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != ".."
               && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
               && !relative.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal);
    }
}
