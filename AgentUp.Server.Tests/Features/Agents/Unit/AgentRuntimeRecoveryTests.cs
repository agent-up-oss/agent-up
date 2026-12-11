using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

public sealed class AgentRuntimeRecoveryTests
{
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
