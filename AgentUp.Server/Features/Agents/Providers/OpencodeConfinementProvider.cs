using AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Providers;

namespace AgentUp.Server.Features.Agents.Providers;

/// <summary>
/// Adds to an OpenCode launch what only the Server knows about the workspace: the shell commands
/// run through, the repository's instruction file, and the paths OpenCode's own tools never open.
/// Its file tools run in the OpenCode process, so the command shell does not hold them.
/// </summary>
public static class OpencodeConfinementProvider
{
    private static readonly string[] InstructionFiles = ["AGENTS.md", "CLAUDE.md"];

    public static bool Applies(IReadOnlyDictionary<string, string> environment) =>
        environment.ContainsKey(OpencodeConfigProvider.ConfigVariable);

    public static IReadOnlyDictionary<string, string> Apply(
        IReadOnlyDictionary<string, string> environment,
        string worktree,
        string agentHome,
        string? shell)
    {
        if (!Applies(environment))
            return environment;
        return new Dictionary<string, string>(environment, StringComparer.Ordinal)
        {
            [OpencodeConfigProvider.ConfigVariable] = OpencodeConfigProvider.Confine(
                environment[OpencodeConfigProvider.ConfigVariable],
                shell,
                Instructions(Path.GetFullPath(worktree)),
                [agentHome, "/proc/"])
        };
    }

    /// <summary>
    /// The first instruction file the repository has. A link that leaves the clone is not one: it
    /// would put a file of the agent's sandbox in the prompt.
    /// </summary>
    private static IReadOnlyList<string> Instructions(string clone) =>
        InstructionFiles
            .Select(name => Path.Join(clone, name))
            .Where(File.Exists)
            .Where(path => (new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path)
                .StartsWith(clone + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Take(1)
            .ToArray();
}
