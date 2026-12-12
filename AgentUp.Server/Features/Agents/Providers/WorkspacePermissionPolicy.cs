using System.Text.Json;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Providers;

/// <summary>Evaluates every permission against the current saved grants, including during recovery.</summary>
public sealed class WorkspacePermissionPolicy(IAgentWorkspaceSettingsRepository settings, string workspaceId) : IAgentPermissionPolicy
{
    public PermissionDecision? Decide(JsonElement request)
    {
        var current = settings.Get(workspaceId);
        var grants = TeamMemberGrants.For(current.Member);
        if (current.PolicyRules.Any(rule => grants.Exceeds(rule) is not null)) return null;
        return new DeclaredPermissionPolicy(current.PolicyRules).Decide(request);
    }
}
