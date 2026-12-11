using AgentUp.Server.Features.Agents.DTOs;

namespace AgentUp.Server.Features.Agents.Models;

/// <summary>Only runtime transport/context failures are retried; policy and task outcomes are not.</summary>
public static class AgentRuntimeRecovery
{
    public const int Limit = 3;

    public static bool NeedsFreshSession(string? cause) =>
        cause?.Contains("Compaction summary reached the output token limit", StringComparison.OrdinalIgnoreCase) == true;

    public static bool CanRetry(LoopRunResult result) => result.Terminal == LoopTerminal.Failed
        && (result.StopReason == "host_unavailable" || NeedsFreshSession(result.BlockReason)
            || result.BlockReason?.Contains("upstream unavailable", StringComparison.OrdinalIgnoreCase) == true
            || result.BlockReason?.Contains("prefill memory guard rejected", StringComparison.OrdinalIgnoreCase) == true);
}
