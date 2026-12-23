using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Support;

/// <summary>The command that starts one agent, with no extra environment and no Nix shell.</summary>
internal sealed class AgentCommandBuilder(string fileName, IReadOnlyList<string> arguments)
{
    public AgentCommand Build() => new(fileName, arguments);
}
