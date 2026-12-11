using System.Text.Json;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;
using AgentUp.Server.Features.Agents.Services;
using ModelContextProtocol.Server;
using AgentUp.Server.Features.Capabilities.Controllers;
using AgentUp.Server.Features.Capabilities.Interfaces;
using AgentUp.Server.Features.Capabilities.Services;
using AgentUp.Server.Features.Ports.Controllers;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Features.Workspaces.Services;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class AutonomousWorkspaceServiceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Recovery_respects_revoked_policy_and_explicit_agent_stop(bool stop)
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await HostAsync(waitForWork: async token =>
        {
            waiting.TrySetResult();
            await resume.Task.WaitAsync(token);
        });
        await ReadyAsync(host);
        host.Process.PromptFailure = new InvalidOperationException("upstream unavailable");
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);
        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (stop)
            await new AgentUp.Server.Features.Agents.Controllers.AgentsController(host.Scheduling,
                new AgentEventService(new AgentEventFrameProvider())).StopAsync(host.WorkspaceId, CancellationToken.None);
        else
            await host.Autonomy.SetPolicyAsync(host.WorkspaceId, []);
        resume.TrySetResult();
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal is not null);
        Assert.That(host.Process.Prompts, Has.Count.EqualTo(1));
        Assert.That(host.Autonomy.Status(host.WorkspaceId).Terminal,
            Is.EqualTo(stop ? LoopTerminal.Cancelled : LoopTerminal.BlockedPolicy));
    }

    [Test]
    public async Task GetStatusAsync_returnsTheOrderedPreconditionChain()
    {
        var host = await HostAsync();

        var status = await host.Autonomy.GetStatusAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(status.Enabled, Is.False);
            Assert.That(status.Preconditions.Select(item => item.Id), Is.EqualTo(new[]
            {
                "forgeCapabilityEnabled",
                "hostConnectionAuthorized",
                "agentAvailable",
                "autonomyEnabled"
            }));
            Assert.That(status.Preconditions.Single(item => item.Id == "hostConnectionAuthorized").Satisfied, Is.False);
            Assert.That(status.Preconditions.Single(item => item.Id == "autonomyEnabled").Satisfied, Is.False);
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task GetStatusAsync_marksHostAndAutonomyAfterEnablement()
    {
        var host = await HostAsync();
        host.Settings.Save(host.Settings.Get(host.WorkspaceId) with { HostConnectionAuthorized = true });
        Assert.That(host.Autonomy.TryEnableServer(out _), Is.True);

        var status = await host.Autonomy.GetStatusAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(status.Enabled, Is.True);
            Assert.That(status.Preconditions.Single(item => item.Id == "hostConnectionAuthorized").Satisfied, Is.True);
            Assert.That(status.Preconditions.Single(item => item.Id == "autonomyEnabled").Satisfied, Is.True);
            Assert.That(status.Preconditions.Single(item => item.Id == "autonomyEnabled").Remedy, Is.Null);
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task GetStatusAsync_marksForgeWhenAPackageIsEnabled()
    {
        var host = await HostAsync(packages: new FakeEnabledCapabilityPackages().WithForges(new StubForgeCapability()));

        var status = await host.Autonomy.GetStatusAsync(CancellationToken.None);

        Assert.That(status.Preconditions.Single(item => item.Id == "forgeCapabilityEnabled").Satisfied, Is.True);
        Assert.That(status.Preconditions.Single(item => item.Id == "forgeCapabilityEnabled").Remedy, Is.Null);
        await host.DisposeAsync();
    }

    [Test]
    public async Task GetStatusAsync_readsInjectedHostPresence()
    {
        var host = await HostAsync(hostPresence: new FixedHostPresence(true));

        var status = await host.Autonomy.GetStatusAsync(CancellationToken.None);

        Assert.That(host.Autonomy.HostConnectionPresent, Is.True);
        Assert.That(status.Preconditions.Single(item => item.Id == "hostConnectionAuthorized").Satisfied, Is.True);
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_refusesWhenTheServerIsNotEnabled()
    {
        var host = await HostAsync();

        var result = await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);

        Assert.That(result.Error, Does.Contain("autonomyEnabled"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_refusesWhenPreconditionsAreUnmet()
    {
        var host = await HostAsync();
        host.Settings.Save(host.Settings.Get(host.WorkspaceId) with { HostConnectionAuthorized = true });
        Assert.That(host.Autonomy.TryEnableServer(out _), Is.True);

        var result = await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);

        Assert.That(result.Error, Does.Contain("boundAgent"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_idlesWhenTheAssignedQueueIsEmpty()
    {
        var host = await HostAsync();
        await ReadyAsync(host);

        var result = await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

        Assert.Multiple(() =>
        {
            Assert.That(result.Error, Is.Null);
            Assert.That(host.Autonomy.Status(host.WorkspaceId).StopReason, Is.EqualTo("queue_empty"));
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_completesAssignedIssuesInDeclaredOrder()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        host.Issues.Replace(host.WorkspaceId, [
            ServerDomain.Issue().Numbered(2).Titled("Second").WithBody("b").Build(),
            ServerDomain.Issue().Numbered(1).Titled("First").WithBody("a").Build()
        ]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

        Assert.That(host.Process.Prompts.First(), Does.Contain("issue #1"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task ReconcileAfterRestart_marksAnActiveLoopFailedInsteadOfResuming()
    {
        var host = await HostAsync();
        host.Settings.Save(host.Settings.Get(host.WorkspaceId) with
        {
            AutonomyActive = true,
            Loop = new LoopStatusSnapshot(true, "running", null, null, null, null, [])
        });

        host.Autonomy.ReconcileAfterRestart();
        var status = host.Autonomy.Status(host.WorkspaceId);

        Assert.Multiple(() =>
        {
            Assert.That(status.Active, Is.False);
            Assert.That(status.Terminal, Is.EqualTo(LoopTerminal.Failed));
            Assert.That(status.StopReason, Is.EqualTo("restarted"));
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task Setters_returnNotFoundForAnUnknownWorkspace()
    {
        var host = await HostAsync();
        var hostConnection = await host.Autonomy.SetHostConnectionAsync("missing", true);
        var policy = await host.Autonomy.SetPolicyAsync("missing", []);
        var role = await host.Autonomy.SetRoleAsync("missing", null);
        var order = await host.Autonomy.SetQueueOrderAsync("missing", AssignedIssueOrder.NumberAsc);
        var activate = await host.Autonomy.ActivateAsync("missing", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(hostConnection.Found, Is.False);
            Assert.That(policy.Found, Is.False);
            Assert.That(role.Found, Is.False);
            Assert.That(order.Found, Is.False);
            Assert.That(activate.Found, Is.False);
            Assert.That(host.Autonomy.Deactivate("missing").Found, Is.False);
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task SetQueueOrderAndRole_persistOnAKnownWorkspace()
    {
        var host = await HostAsync();
        await host.Autonomy.SetQueueOrderAsync(host.WorkspaceId, AssignedIssueOrder.UpdatedAsc);
        await host.Autonomy.SetRoleAsync(
            host.WorkspaceId,
            new AgentRoleDefinition("Ship", ["read_file"], RoleTriggerKind.IssueAssigned, RoleTerminationKind.ProposalOpened));
        host.Autonomy.RestrictRoleTools(new McpServerOptions(), host.WorkspaceId);
        host.Autonomy.RestrictRoleTools(new McpServerOptions(), null);
        host.Autonomy.DisableServer();

        Assert.Multiple(() =>
        {
            Assert.That(host.Settings.Get(host.WorkspaceId).QueueOrder, Is.EqualTo(AssignedIssueOrder.UpdatedAsc));
            Assert.That(host.Autonomy.RoleTools(host.WorkspaceId), Is.EqualTo(new[] { "read_file" }));
            Assert.That(host.Autonomy.ServerEnabled, Is.False);
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task RunAsync_blocksWhenTheHostQueueThrows()
    {
        var host = await HostAsync(new ThrowingAssignedIssueQueue());
        await ReadyAsync(host);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.BlockedHostUnavailable);

        Assert.That(host.Autonomy.Status(host.WorkspaceId).StopReason, Is.EqualTo("host_unavailable"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task RunAsync_blocksWhenScheduleFails()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        await host.Workspaces.UpdateBoundAgentAsync(host.WorkspaceId, "cursor");
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Failed);

        Assert.That(host.Autonomy.Status(host.WorkspaceId).StopReason, Is.EqualTo("schedule"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task RunAsync_blocksWhenPreconditionsFailOnTheNextTask()
    {
        var settings = new InMemoryAgentWorkspaceSettingsRepository();
        var host = await HostAsync(new ClearingAssignedIssueQueue(settings), settings);
        await ReadyAsync(host);
        host.Issues.Replace(host.WorkspaceId, [
            ServerDomain.Issue().Numbered(1).Build(),
            ServerDomain.Issue().Numbered(2).Titled("Two").Build()
        ]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.BlockedPrecondition);

        Assert.That(host.Autonomy.Status(host.WorkspaceId).StopReason, Is.EqualTo("precondition"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_replacesAPreviousRun()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        host.Process.HoldPrompt = true;
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);
        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Phase == "running");

        var second = await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);

        Assert.That(second.Error, Is.Null);
        await host.DisposeAsync();
    }

    [Test]
    public async Task Deactivate_stopsARunningLoop()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        host.Process.HoldPrompt = true;
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);
        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Phase == "running");

        var stopped = host.Autonomy.Deactivate(host.WorkspaceId);

        Assert.Multiple(() =>
        {
            Assert.That(stopped.Error, Is.Null);
            Assert.That(host.Autonomy.Status(host.WorkspaceId).Terminal, Is.EqualTo(LoopTerminal.Cancelled));
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_drainsProposalsWhenTheRoleTriggerIsProposalAwaitingReview()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        await host.Autonomy.SetRoleAsync(
            host.WorkspaceId,
            new AgentRoleDefinition("Review", [], RoleTriggerKind.ProposalAwaitingReview, RoleTerminationKind.ReviewSubmitted));
        // The review is submitted during the turn, the way an in-process reviewer's tool does it.
        host.Process.BeforePromptCompletes = _ =>
        {
            host.Progress.Record(host.WorkspaceId, RoleTerminationKind.ReviewSubmitted);
            return Task.CompletedTask;
        };
        host.Proposals.Replace(host.WorkspaceId, [
            new AssignedProposal("p1", "Open the review", "body", DateTimeOffset.UnixEpoch, "https://example/p1")
        ]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

        Assert.That(host.Process.Prompts.First(), Does.Contain("Open the review"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_blocksWhenRoleTerminationIsUnmetAfterCompleted()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        await host.Autonomy.SetRoleAsync(
            host.WorkspaceId,
            new AgentRoleDefinition("Ship", [], RoleTriggerKind.IssueAssigned, RoleTerminationKind.ProposalOpened));
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.BlockedAwaitingInput);

        Assert.That(host.Autonomy.Status(host.WorkspaceId).StopReason, Is.EqualTo("termination"));
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_skipsAnIssueTheHostQueueKeepsReturning()
    {
        var host = await HostAsync(new StickyAssignedIssueQueue());
        await ReadyAsync(host);
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

        Assert.That(host.Process.Prompts, Has.Count.EqualTo(1));
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_keepsTheOriginalTaskWhenSteeringArrives()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        host.Process.HoldPrompt = true;
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Titled("Keep this task").Build()]);
        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Process.Prompts.Count > 0);

        await host.Scheduling.PromptAsync(host.WorkspaceId, "Rewrite this as a different task", CancellationToken.None);
        host.Process.HoldPrompt = false;
        host.Process.CompletePrompt();
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal is not null);

        Assert.Multiple(() =>
        {
            Assert.That(host.Process.Prompts.First(), Does.Contain("Keep this task"));
            Assert.That(host.Process.Prompts.Any(prompt => prompt.Contains("do not rewrite the task", StringComparison.Ordinal)), Is.True);
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task ReconcileAfterRestart_cancelsALiveRun()
    {
        var host = await HostAsync();
        await ReadyAsync(host);
        host.Process.HoldPrompt = true;
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);
        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Phase == "running");

        host.Autonomy.ReconcileAfterRestart();

        Assert.Multiple(() =>
        {
            Assert.That(host.Autonomy.Status(host.WorkspaceId).Active, Is.False);
            Assert.That(host.Autonomy.Status(host.WorkspaceId).StopReason, Is.EqualTo("restarted"));
        });
        await host.DisposeAsync();
    }

    [TestCase(false, "upstream unavailable")]
    [TestCase(true, "upstream unavailable")]
    [TestCase(true, "Compaction summary reached the output token limit")]
    public async Task ActivateAsync_stopsAfterThreeRuntimeRecoveryAttempts(bool teamPipeline, string failure)
    {
        var waits = 0;
        await using var host = await HostAsync(pipeline: teamPipeline ? new RecordingTaskPipeline() : null, waitForWork: _ =>
        {
            waits++;
            return Task.CompletedTask;
        });
        await ReadyAsync(host);
        host.Process.PromptFailure = new InvalidOperationException(failure);
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal is not null);

        Assert.That(host.Process.Prompts, Has.Count.EqualTo(4));
        Assert.That(waits, Is.EqualTo(3));
        Assert.That(host.Autonomy.Status(host.WorkspaceId).Terminal, Is.EqualTo(LoopTerminal.Failed));
    }

    [Test]
    public async Task ActivateAsync_doesNotRecoverAfterAutonomyIsDisabledDuringBackoff()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await HostAsync(waitForWork: async token =>
        {
            waiting.TrySetResult();
            await resume.Task.WaitAsync(token);
        });
        await ReadyAsync(host);
        host.Process.PromptFailure = new InvalidOperationException("upstream unavailable");
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);
        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));

        host.Autonomy.DisableServer();
        resume.TrySetResult();
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal is not null);

        Assert.That(host.Process.Prompts, Has.Count.EqualTo(1));
    }

    private static async Task ReadyAsync(Host host)
    {
        await host.Workspaces.UpdateBoundAgentAsync(host.WorkspaceId, "codex");
        host.Settings.Save(host.Settings.Get(host.WorkspaceId) with
        {
            PolicyRules = [new PermissionRuleBuilder("all", PermissionRuleKind.WorktreeWrite).Build()],
            HostConnectionAuthorized = true
        });
        Assert.That(host.Autonomy.TryEnableServer(out _), Is.True);
        host.Process.PromptResult = JsonSerializer.SerializeToElement(new { stopReason = "end_turn", completed = true });
    }

    private static async Task ReadyEpicManagerAsync(Host host)
    {
        await ReadyAsync(host);
        await host.Workspaces.UpdateBoundAgentAsync(host.WorkspaceId, InProcessAgents.Ollama);
        host.Settings.Save(host.Settings.Get(host.WorkspaceId) with
        {
            Member = TeamMemberKind.EpicManager,
            PolicyRules = [new PermissionRuleBuilder("browse", PermissionRuleKind.Network).Build()]
        });
    }

    [Test]
    public async Task ActivateAsync_waitsForWorkInsteadOfStoppingWhenTheTeamPipelineIsOn()
    {
        var waits = 0;
        var pipeline = new RecordingTaskPipeline();
        var host = await HostAsync(pipeline: pipeline, waitForWork: async token =>
        {
            waits++;
            await Task.Delay(Timeout.Infinite, token);
        });
        await using (host)
        {
            await ReadyAsync(host);

            await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
            await WaitUntilAsync(() => waits == 1);

            // A reviewer has nothing until an author opens a proposal: the loop stays on and waits.
            Assert.Multiple(() =>
            {
                Assert.That(host.Autonomy.Status(host.WorkspaceId).Active, Is.True);
                Assert.That(host.Autonomy.Status(host.WorkspaceId).Terminal, Is.EqualTo(LoopTerminal.Idle));
            });
        }
    }

    [Test]
    public async Task ActivateAsync_schedulesAReviewerWhenAHostPullAppearsWhileIdle()
    {
        var pipeline = new RecordingTaskPipeline();
        var sync = new DeferredHostReviewSync();
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waits = 0;
        var host = await HostAsync(pipeline: pipeline, waitForWork: async token =>
        {
            waits++;
            if (waits == 1)
                await resume.Task.WaitAsync(token);
            else
                await Task.Delay(Timeout.Infinite, token);
        }, hostReviews: sync);
        await using (host)
        {
            await ReadyAsync(host);
            host.Settings.Save(host.Settings.Get(host.WorkspaceId) with { Member = TeamMemberKind.DevReviewer });
            sync.Queue = host.Proposals;
            sync.Proposal = new AssignedProposal("42", "Product cards", "", DateTimeOffset.UtcNow, "https://example.test/42", 42);

            await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
            await WaitUntilAsync(() => waits == 1);
            Assert.That(pipeline.Prepared, Is.Empty);
            resume.SetResult();
            await WaitUntilAsync(() => pipeline.Prepared.Count == 1);

            Assert.That(pipeline.Prepared.Single(), Is.EqualTo(host.WorkspaceId));
        }
    }

    [Test]
    public async Task ActivateAsync_promptsWithThePipelinesPlanOnTheLiveSessionAndBlocksOnItsOutcome()
    {
        var pipeline = new RecordingTaskPipeline { Outcome = TaskTurnOutcome.Blocked("nothing_to_propose", "No file changed.") };
        var host = await HostAsync(pipeline: pipeline);
        await using (host)
        {
            await ReadyAsync(host);
            host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

            await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
            await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Phase == "blocked");
            var status = host.Autonomy.Status(host.WorkspaceId);

            Assert.Multiple(() =>
            {
                Assert.That(host.Process.Prompts.Single(), Does.Contain("planned prompt"));
                Assert.That(host.Process.Methods.Count(method => method == "session/new"), Is.EqualTo(1), "the first activation keeps the live session");
                Assert.That(status.StopReason, Is.EqualTo("nothing_to_propose"));
                Assert.That(status.BlockReason, Is.EqualTo("No file changed."));
            });
        }
    }

    [Test]
    public async Task ActivateAsync_blocksWhenThePipelineCannotPrepareTheClone()
    {
        var pipeline = new RecordingTaskPipeline { Plan = TaskTurnPlan.Refused("git fetch failed") };
        var host = await HostAsync(pipeline: pipeline);
        await ReadyAsync(host);
        host.Issues.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Phase == "blocked");

        Assert.Multiple(() =>
        {
            Assert.That(host.Autonomy.Status(host.WorkspaceId).StopReason, Is.EqualTo("prepare"));
            Assert.That(host.Process.Prompts, Is.Empty);
        });
        await host.DisposeAsync();
    }

    private sealed class RecordingTaskPipeline : ITaskPipeline
    {
        public TaskTurnPlan Plan { get; init; } = TaskTurnPlan.Ready("planned prompt");

        public TaskTurnOutcome Outcome { get; init; } = TaskTurnOutcome.Done();

        public List<string> Prepared { get; } = [];

        public Task<TaskTurnPlan> PrepareAsync(string workspaceId, AgentRoleDefinition role, AssignedIssue task, CancellationToken cancellationToken)
        {
            Prepared.Add(workspaceId);
            return Task.FromResult(Plan);
        }

        public Task<TaskTurnOutcome> FinishAsync(string workspaceId, AgentRoleDefinition role, AssignedIssue task, LoopRunResult result, CancellationToken cancellationToken)
            => Task.FromResult(Outcome);

        public string LifecycleKey(string workspaceId, AssignedIssue task) =>
            AgentLifecycleKeys.Ticket("", "", task.Number);
    }

    [Test]
    public async Task ActivateAsync_worksNothingTheQueueWillNotHandOver()
    {
        var queue = new RefusingAssignedIssueQueue();
        var host = await HostAsync(queue);
        await ReadyAsync(host);
        queue.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

        Assert.That(host.Process.Prompts, Is.Empty);
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_takesTheTaskBeforeItPromptsAndRetiresItWhenDone()
    {
        var queue = new RecordingAssignedIssueQueue();
        var host = await HostAsync(queue);
        await ReadyAsync(host);
        queue.Replace(host.WorkspaceId, [ServerDomain.Issue().Build()]);

        await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
        await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

        Assert.Multiple(() =>
        {
            Assert.That(queue.HeldBeforeFirstPrompt, Is.True);
            Assert.That(queue.Completed, Has.Count.EqualTo(1));
        });
        await host.DisposeAsync();
    }

    [Test]
    public async Task ActivateAsync_assessesAMergedEpicAndRetiresIt()
    {
        var epics = new MemoryAssignedEpicQueue();
        var host = await HostAsync(epics: epics);
        await using (host)
        {
            await ReadyEpicManagerAsync(host);
            epics.Seed(ServerDomain.Issue()
                .Numbered(3)
                .Identified("epic:acme/widgets#3:pr:9")
                .Titled("Checkout")
                .Build());

            await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
            await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

            Assert.Multiple(() =>
            {
                Assert.That(host.Process.Prompts.Single(), Does.Contain("Assess epic #3"));
                Assert.That(epics.Completed, Has.Count.EqualTo(1));
            });
        }
    }

    [Test]
    public async Task ActivateAsync_preparesAnEpicManagerThroughThePipeline()
    {
        var pipeline = new RecordingTaskPipeline();
        var epics = new MemoryAssignedEpicQueue();
        var host = await HostAsync(pipeline: pipeline, epics: epics);
        await using (host)
        {
            await ReadyEpicManagerAsync(host);
            epics.Seed(ServerDomain.Issue()
                .Numbered(3)
                .Identified("epic:acme/widgets#3:pr:9")
                .Titled("Checkout")
                .Build());

            await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
            await WaitUntilAsync(() => pipeline.Prepared.Count == 1);

            Assert.Multiple(() =>
            {
                Assert.That(host.Process.Prompts.Single(), Does.Contain("planned prompt"));
                Assert.That(epics.Held(host.WorkspaceId)!.Number, Is.EqualTo(3));
            });
            host.Autonomy.Deactivate(host.WorkspaceId);
        }
    }

    [Test]
    public async Task ActivateAsync_idlesWhenAnEpicManagerHasNoEpicQueue()
    {
        var host = await HostAsync();
        await using (host)
        {
            await ReadyEpicManagerAsync(host);

            await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
            await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

            Assert.That(host.Process.Prompts, Is.Empty);
        }
    }

    [Test]
    public async Task ActivateAsync_skipsAnEpicAnotherManagerAlreadyTook()
    {
        var epics = new MemoryAssignedEpicQueue { RefuseTake = true };
        var host = await HostAsync(epics: epics);
        await using (host)
        {
            await ReadyEpicManagerAsync(host);
            epics.Seed(ServerDomain.Issue()
                .Numbered(3)
                .Identified("epic:acme/widgets#3:pr:9")
                .Titled("Checkout")
                .Build());

            await host.Autonomy.ActivateAsync(host.WorkspaceId, CancellationToken.None);
            await WaitUntilAsync(() => host.Autonomy.Status(host.WorkspaceId).Terminal == LoopTerminal.Idle);

            Assert.That(host.Process.Prompts, Is.Empty);
        }
    }

    private static async Task<Host> HostAsync(
        IAssignedIssueQueue? issues = null,
        InMemoryAgentWorkspaceSettingsRepository? settings = null,
        IEnabledCapabilityPackages? packages = null,
        IHostConnectionPresence? hostPresence = null,
        ITaskPipeline? pipeline = null,
        Func<CancellationToken, Task>? waitForWork = null,
        IHostReviewSync? hostReviews = null,
        IAssignedEpicQueue? epics = null)
    {
        var registry = new WorkspaceRegistry(
            new InMemoryWorkspaceRepository(),
            new PortsController(new InMemoryPortAllocationService()),
            new CapabilitiesController(new CapabilityReconciliationService()),
            new WorkspaceEventBus());
        await registry.StartAsync(CancellationToken.None);
        var workspace = await registry.RegisterAsync(
            ServerDomain.Workspace().Named("Workspace").At("/repo").AtCommit("abc").Build());
        var workspaces = new WorkspaceQueryController(registry);
        settings ??= new InMemoryAgentWorkspaceSettingsRepository();
        var process = new FakeAgentProcessProvider();
        var command = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var commands = new AgentCommandProvider(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Agents:Codex:Command"] = command,
                [InProcessAgents.OllamaModelSetting] = "test"
            }).Build());
        var events = new AgentEventService(new AgentEventFrameProvider());
        var scheduling = new AgentSchedulingService(
            workspaces,
            new FakeAgentProcessFactory(process),
            commands,
            new FakeSubscriptionLoginProvider(),
            new FakeProcessEnvironmentProvider(),
            new FakeClaudeCredentialStore(),
            new AgentSubscriptionAuth(),
            new AgentEventFrameProvider(),
            events,
            NullLogger<AgentSchedulingService>.Instance,
            settings: settings);
        issues ??= new MemoryAssignedIssueQueue();
        var proposals = new MemoryAssignedProposalQueue();
        var progress = new MemoryRoleProgress();
        var git = new FakeGitWorkingTreeProvider();
        var preconditions = new LoopPreconditionProvider(
            workspaces,
            new AgentUp.Server.Features.Git.Controllers.GitQueryController(
                new AgentUp.Server.Features.Git.Services.GitChangeTreeService(
                    workspaces, git, new FakeWorkspacePromptGuard())),
            Commits(git),
            settings,
            new AlwaysSupportedInspector());
        var autonomy = new AutonomousWorkspaceService(
            new ConfiguredAutonomySettings(new ConfigurationBuilder().AddInMemoryCollection().Build(), settings, hostPresence),
            settings,
            preconditions,
            issues,
            proposals,
            progress,
            scheduling,
            new AutonomousLoopService(scheduling, new LoopInvariantGuard(), new ImmediateLoopBackoff()),
            workspaces,
            new RoleToolFilterProvider(),
            packages,
            hostPresence,
            pipeline,
            waitForWork,
            hostReviews,
            epics);
        return new Host(workspace.Id, workspaces, settings, process, issues, proposals, progress, autonomy, scheduling);
    }

    private static AgentUp.Server.Features.Commits.Controllers.CommitsController Commits(FakeGitWorkingTreeProvider git)
        => new(new AgentUp.Server.Features.Commits.Services.CommitsService(
            new EmptyCommitsQueue(),
            new EmptyCommitsGit(),
            new AgentUp.CommitPolicy.Features.CommitPolicy.Providers.CommitPolicyProvider()));

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        Assert.That(condition(), Is.True);
    }

    private sealed record Host(
        string WorkspaceId,
        WorkspaceQueryController Workspaces,
        InMemoryAgentWorkspaceSettingsRepository Settings,
        FakeAgentProcessProvider Process,
        IAssignedIssueQueue Issues,
        MemoryAssignedProposalQueue Proposals,
        MemoryRoleProgress Progress,
        AutonomousWorkspaceService Autonomy,
        AgentSchedulingService Scheduling) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Autonomy.Deactivate(WorkspaceId);
            await Scheduling.DisposeAsync();
        }
    }

    private sealed class StickyAssignedIssueQueue : IAssignedIssueQueue
    {
        private IReadOnlyList<AssignedIssue> _items = [];

        public Task<IReadOnlyList<AssignedIssue>> ListAssignedAsync(
            string workspaceId,
            AssignedIssueOrder order,
            CancellationToken cancellationToken) =>
            Task.FromResult(_items);

        public void Replace(string workspaceId, IReadOnlyList<AssignedIssue> issues)
        {
            if (_items.Count == 0)
                _items = issues;
        }

        public Task<bool> TryHoldAsync(string workspaceId, string issueId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task CompleteAsync(string workspaceId, string issueId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class ThrowingAssignedIssueQueue : IAssignedIssueQueue
    {
        public Task<IReadOnlyList<AssignedIssue>> ListAssignedAsync(
            string workspaceId,
            AssignedIssueOrder order,
            CancellationToken cancellationToken)
            => throw new HttpRequestException("GitHub is unavailable.");

        public void Replace(string workspaceId, IReadOnlyList<AssignedIssue> issues)
        {
        }

        public Task<bool> TryHoldAsync(string workspaceId, string issueId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task CompleteAsync(string workspaceId, string issueId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class ClearingAssignedIssueQueue(InMemoryAgentWorkspaceSettingsRepository settings) : IAssignedIssueQueue
    {
        private IReadOnlyList<AssignedIssue> _items = [];

        public Task<IReadOnlyList<AssignedIssue>> ListAssignedAsync(
            string workspaceId,
            AssignedIssueOrder order,
            CancellationToken cancellationToken)
            => Task.FromResult(_items);

        public void Replace(string workspaceId, IReadOnlyList<AssignedIssue> issues)
        {
            var draining = _items.Count > 0 && issues.Count < _items.Count;
            _items = issues;
            if (draining)
                settings.Save(settings.Get(workspaceId) with { PolicyRules = [] });
        }

        public Task<bool> TryHoldAsync(string workspaceId, string issueId, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task CompleteAsync(string workspaceId, string issueId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    /// <summary>A queue whose tasks another workspace already holds: nothing may be worked here.</summary>
    private sealed class RefusingAssignedIssueQueue : IAssignedIssueQueue
    {
        private IReadOnlyList<AssignedIssue> _items = [];

        public Task<IReadOnlyList<AssignedIssue>> ListAssignedAsync(
            string workspaceId,
            AssignedIssueOrder order,
            CancellationToken cancellationToken) => Task.FromResult(_items);

        public void Replace(string workspaceId, IReadOnlyList<AssignedIssue> issues) => _items = issues;

        public Task<bool> TryHoldAsync(string workspaceId, string issueId, CancellationToken cancellationToken)
        {
            _items = [];
            return Task.FromResult(false);
        }

        public Task CompleteAsync(string workspaceId, string issueId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class DeferredHostReviewSync : IHostReviewSync
    {
        public MemoryAssignedProposalQueue? Queue { get; set; }

        public AssignedProposal? Proposal { get; set; }

        public Task SyncAsync(string workspaceId, CancellationToken cancellationToken)
        {
            Calls++;
            if (Calls >= 2 && Queue is not null && Proposal is not null)
                Queue.Replace(workspaceId, [Proposal]);
            return Task.CompletedTask;
        }

        public int Calls { get; private set; }
    }

    private sealed class RecordingAssignedIssueQueue : IAssignedIssueQueue
    {
        private IReadOnlyList<AssignedIssue> _items = [];

        public bool HeldBeforeFirstPrompt { get; private set; }

        public List<string> Completed { get; } = [];

        public Task<IReadOnlyList<AssignedIssue>> ListAssignedAsync(
            string workspaceId,
            AssignedIssueOrder order,
            CancellationToken cancellationToken) => Task.FromResult(_items);

        public void Replace(string workspaceId, IReadOnlyList<AssignedIssue> issues) => _items = issues;

        public Task<bool> TryHoldAsync(string workspaceId, string issueId, CancellationToken cancellationToken)
        {
            HeldBeforeFirstPrompt = true;
            _items = [];
            return Task.FromResult(true);
        }

        public Task CompleteAsync(string workspaceId, string issueId, CancellationToken cancellationToken)
        {
            Completed.Add(issueId);
            return Task.CompletedTask;
        }
    }

    private sealed class AlwaysSupportedInspector : AgentUp.Server.Features.Agents.Interfaces.IEnabledAgentInspector
    {
        public bool SupportsPermissionRequests(string agentModuleId) => true;
    }

    private sealed class FixedHostPresence(bool present) : IHostConnectionPresence
    {
        public bool IsPresent() => present;
        public bool IsPresent(string workspaceId) => present;
    }

    private sealed class EmptyCommitsQueue : AgentUp.Server.Features.Commits.Interfaces.ICommitsQueueProvider
    {
        public Task<AgentUp.Server.Features.Commits.Models.CommitsQueue> ReadAsync(string worktreePath, CancellationToken cancellationToken = default)
            => Task.FromResult(AgentUp.Server.Features.Commits.Models.CommitsQueue.Empty());

        public Task WriteAsync(string worktreePath, AgentUp.Server.Features.Commits.Models.CommitsQueue queue, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SavePatchAsync(string worktreePath, string patchKey, string patch, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task DeletePatchAsync(string worktreePath, string patchKey, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<string?> ReadPatchAsync(string worktreePath, string patchKey, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);

        public Task<T> WithLockAsync<T>(string worktreePath, Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
            => operation(cancellationToken);
    }

    private sealed class EmptyCommitsGit : AgentUp.Server.Features.Commits.Interfaces.ICommitsGitProvider
    {
        public Task<string> GetRepoRootAsync(string worktreePath, CancellationToken cancellationToken = default)
            => Task.FromResult("/repo");

        public Task<IReadOnlyList<string>> GetModifiedFilesAsync(string worktreePath, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> GetStagedFilesAsync(string worktreePath, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> GetUntrackedFilesAsync(string worktreePath, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string> GetDiffAsync(string worktreePath, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
            => Task.FromResult(string.Empty);

        public Task<bool> HasStagedChangesAsync(string worktreePath, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<AgentUp.Server.Features.Commits.Models.GitOperationState> GetOperationStateAsync(string worktreePath, CancellationToken cancellationToken = default)
            => Task.FromResult(AgentUp.Server.Features.Commits.Models.GitOperationState.None);

        public Task ApplyPatchAsync(string worktreePath, string patch, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task RestoreFilesAsync(string worktreePath, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
