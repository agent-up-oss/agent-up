using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

public sealed class AgentRuntimeRecoveryTests
{
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("COMPACTION SUMMARY REACHED THE OUTPUT TOKEN LIMIT", true)]
    public void Recovery_handles_missing_diagnostics_and_lost_runtime_sessions(string? reason, bool fresh)
    {
        var result = new LoopRunResultBuilder().Build() with { Terminal = LoopTerminal.Failed, BlockReason = reason };
        Assert.That(AgentRuntimeRecovery.CanRetry(result), Is.EqualTo(fresh));
        Assert.That(AgentRuntimeRecovery.NeedsFreshSession(reason), Is.EqualTo(fresh));
        Assert.That(AgentRuntimeRecovery.CanRetry(result with { StopReason = "host_unavailable" }), Is.True);
    }

    [TestCase(LoopTerminal.Failed, "upstream unavailable", true)]
    [TestCase(LoopTerminal.Failed, "Compaction summary reached the output token limit", true)]
    [TestCase(LoopTerminal.Failed, "prefill memory guard rejected this prompt", true)]
    [TestCase(LoopTerminal.Failed, "test assertion failed", false)]
    [TestCase(LoopTerminal.BlockedPolicy, "upstream unavailable", false)]
    [TestCase(LoopTerminal.Cancelled, "upstream unavailable", false)]
    public void Recovery_distinguishes_runtime_faults_from_task_failures_and_operator_stops(LoopTerminal terminal, string reason, bool expected)
    {
        var result = new LoopRunResultBuilder().Build() with { Terminal = terminal, BlockReason = reason };
        Assert.That(AgentRuntimeRecovery.CanRetry(result), Is.EqualTo(expected));
    }
}
