namespace AgentUp.Server.Features.Agents.Interfaces;

/// <summary>Builds the Nix shell an agent needs on the Server's host, before the agent is sandboxed.</summary>
public interface IAgentNixShell
{
    /// <summary>The variables the shell sets, such as the PATH that holds its packages.</summary>
    /// <param name="shell">The generated <c>default.nix</c>.</param>
    /// <param name="path">The PATH the shell's packages are put in front of.</param>
    /// <exception cref="InvalidOperationException">Nix could not build the shell.</exception>
    Task<IReadOnlyDictionary<string, string>> ResolveAsync(string shell, string? path, CancellationToken cancellationToken);
}
