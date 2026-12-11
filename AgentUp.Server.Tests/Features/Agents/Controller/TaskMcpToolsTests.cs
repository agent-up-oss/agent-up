using AgentUp.Sdk.Forge;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Git.DTOs;
using AgentUp.Server.Features.TaskSource.DTOs;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Agents.Controller;

/// <summary>
/// The task tools an agent has. Everything around them - commit, push, proposal, review,
/// attachments, follow-up tickets - is the Server's, and these tests hold that line from the tool boundary.
/// </summary>
[TestFixture]
public sealed class TaskMcpToolsTests
{
    [Test]
    public async Task SubmitWork_cannot_publish_changes_for_a_different_active_task()
    {
        var team = await HeldAsync();
        await team.Pipeline.PrepareAsync(team.Bob, Author, Issue, CancellationToken.None);
        team.Settings.Save(team.Settings.Get(team.Bob) with
        {
            Loop = new LoopStatusSnapshot(true, "running", Issue with { Id = "another-task" }, null, null, null, [])
        });
        var previous = team.Git.CommittedMessage;
        var result = await Tools(team).SubmitWork(team.Bob, "Do not move another task's changes.");
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Message, Does.Contain("another task"));
        Assert.That(team.Git.CommittedMessage, Is.EqualTo(previous));
    }

    [Test]
    public async Task SubmitWork_turnsTheAuthorsChangesIntoAProposalForReview()
    {
        var team = await HeldAsync();
        await team.Pipeline.PrepareAsync(team.Bob, Author, Issue, CancellationToken.None);
        team.Git.Changes.Add(new GitChangeEntry("src/greeting.js", GitChangeStatus.Modified));

        var result = await Tools(team).SubmitWork(team.Bob, "Replaced Hello with Ahoy.");

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(team.Git.CommittedMessage, Is.EqualTo("Say Ahoy (#1)\n\nReplaced Hello with Ahoy."));
            Assert.That(team.Queue.Get("acme", "widgets", "1")!.Stage, Is.EqualTo(TaskStage.InReview));
            Assert.That(team.Progress.Satisfied(team.Bob, RoleTerminationKind.ProposalOpened), Is.True);
        });
    }

    [Test]
    public async Task SubmitWork_isRefusedToAReviewer()
    {
        var team = await HeldAsync();

        var result = await Tools(team).SubmitWork(team.Lucy, "I fixed it.");

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("Only an author submits work"));
        });
    }

    // A finding is a comment at a line, a screenshot is a file on the host the review links.
    [Test]
    public async Task SubmitReview_postsTheVerdictWithEachFindingAtItsLineAndEachScreenshotAttached()
    {
        var team = await InReviewAsync();
        team.Evidence.Captures["shot-1"] = ("image/png", [1, 2, 3]);
        team.Forge.Attachment = new AgentUp.Sdk.Forge.ForgeAttachment("screenshot-1.png", "https://example.test/attachments/1");

        var result = await Tools(team).SubmitReview(
            team.Lucy,
            "request_changes",
            "The comma is gone.",
            [new TaskFindingDto("src/greeting.js", 1, "Keep the comma after Ahoy.")],
            ["shot-1"]);
        var task = team.Queue.Get("acme", "widgets", "1")!;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That((team.Forge.LastReview!.Event, team.Forge.LastReview.CommitId), Is.EqualTo(("REQUEST_CHANGES", team.Git.Commit)), "filed against the revision reviewed");
            Assert.That(team.Forge.LastReview.Comments, Is.EqualTo(new[] { new AgentUp.Sdk.Forge.ForgeReviewComment("src/greeting.js", 1, "Keep the comma after Ahoy.") }));
            Assert.That(team.Forge.LastReview.Body, Does.Contain("![Screenshot 1](https://example.test/attachments/1)"));
            Assert.That(task.Stage, Is.EqualTo(TaskStage.ChangesRequested));
            Assert.That(team.Applications.Stopped, Is.EqualTo(new[] { team.Lucy }), "submitting downs the reviewer's workspace");
        });
    }

    // The loop's own end-of-turn fallback must not post the same review a second time.
    [Test]
    public async Task SubmitReview_isTheOnlyReviewPostedForTheTurn()
    {
        var team = await InReviewAsync();

        await Tools(team).SubmitReview(team.Lucy, "approve", "Correct.");
        var finished = await team.Pipeline.FinishAsync(team.Lucy, Reviewer, Issue, new LoopRunResultBuilder().StopReason("submitted").Replying("Done. VERDICT: REQUEST_CHANGES").Build(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(finished.Published, Is.True);
            Assert.That(team.Forge.ReviewCalls, Is.EqualTo(1));
            Assert.That(team.Queue.Get("acme", "widgets", "1")!.Stage, Is.EqualTo(TaskStage.Approved));
        });
    }

    [TestCase("maybe", "verdict must be approve or request_changes")]
    [TestCase("approve", "No screenshot was found for missing-shot")]
    public async Task SubmitReview_refusesWhatItCannotPost(string verdict, string refusal)
    {
        var team = await InReviewAsync();

        var result = await Tools(team).SubmitReview(team.Lucy, verdict, "Looks fine.", null, ["missing-shot"]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Message, Does.Contain(refusal));
            Assert.That(team.Forge.ReviewCalls, Is.Zero);
        });
    }

    [Test]
    public async Task SubmitReview_isRefusedToAnAuthor()
    {
        var team = await InReviewAsync();

        var result = await Tools(team).SubmitReview(team.Bob, "approve", "My own work is great.");

        Assert.That(result.Message, Does.Contain("Only a reviewer submits a review"));
    }

    [Test]
    public async Task GetTask_givesTheReviewerItsRevisionAndWhatToDoNext()
    {
        var team = await InReviewAsync();

        var result = await Tools(team).GetTask(team.Lucy);
        var task = (TaskBriefDto)result.Data!;

        Assert.Multiple(() =>
        {
            Assert.That(task.Role, Is.EqualTo("devReviewer"));
            Assert.That(task.Proposal!.Branch, Is.EqualTo("agent-up/issue-1"));
            Assert.That(task.Next, Does.Contain("submit_review"));
        });
    }

    // The author is called back with every finding at its line and every check with its log.
    [Test]
    public async Task GetTask_givesAnAuthorSentBackTheFindingsAndChecks()
    {
        var team = await InReviewAsync();
        team.Forge.Snapshot = new AgentUp.Sdk.Forge.ForgeHostSnapshot(
            null,
            [new AgentUp.Sdk.Forge.ForgeCheck("test", "completed", "failure", "https://example.test/runs/3")],
            [new AgentUp.Sdk.Forge.ForgeReviewThread("1", "", "Keep the comma.", false, "src/greeting.js", 1, "lucy")],
            null);
        await Tools(team).SubmitReview(team.Lucy, "request_changes", "One finding.");

        var task = (TaskBriefDto)(await Tools(team).GetTask(team.Bob)).Data!;

        Assert.Multiple(() =>
        {
            Assert.That(task.Stage, Is.EqualTo("changesRequested"));
            Assert.That(task.Findings, Is.EqualTo(new[] { new TaskFindingDto("src/greeting.js", 1, "Keep the comma.", "lucy") }));
            Assert.That(task.Checks.Single(), Is.EqualTo(new TaskCheckDto("test", "completed", "failure", "https://example.test/runs/3")));
            Assert.That(task.Reviews.Single().Verdict, Is.EqualTo("requestChanges"));
        });
    }

    [Test]
    public async Task GetTask_saysSoWhenTheMemberHoldsNothing()
    {
        var team = await TaskTeamComposition.ComposeAsync(null);

        var result = await Tools(team).GetTask(team.Lucy);

        Assert.That(result.Succeeded, Is.False);
    }

    [Test]
    public async Task GetEpic_givesTheManagerTheEpicItHolds()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).GetEpic(team.Mia);
        var epic = (EpicBriefDto)result.Data!;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(epic.Number, Is.EqualTo(3));
            Assert.That(epic.Next, Does.Contain("create_ticket"));
        });
    }

    [Test]
    public async Task GetEpic_isEmptyWhenTheMemberHoldsNone()
    {
        var team = await TaskTeamComposition.ComposeAsync(null);

        var result = await Tools(team).GetEpic(team.Mia);

        Assert.That(result.Succeeded, Is.False);
    }

    [Test]
    public async Task GetEpic_isEmptyForAnAuthor()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).GetEpic(team.Bob);

        Assert.That(result.Succeeded, Is.False);
    }

    [Test]
    public async Task CreateTicket_isRefusedToAnAuthor()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).CreateTicket(team.Bob, "Follow-up", "Do the rest.");

        Assert.That(result.Message, Does.Contain("Only an epic manager"));
    }

    [Test]
    public async Task CreateTicket_doesNotEndTheAssessment()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).CreateTicket(team.Mia, "Follow-up", "Do the rest.");

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Message, Does.Contain("no connected host token"));
            Assert.That(team.Epics.Held(team.Mia)!.Number, Is.EqualTo(3));
            Assert.That(team.Applications.Stopped, Is.Empty);
        });
    }

    [Test]
    public async Task CreateTicket_opensAFollowUpOnTheHost()
    {
        var team = await HoldingEpicAsync();
        await ConnectAsync(team);
        team.Forge.CreatedIssue = new ForgeIssue("I-12", 12, "Follow-up", "Do the rest.", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/12");

        var result = await Tools(team).CreateTicket(team.Mia, "Follow-up", "Do the rest.");

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Message, Does.Contain("#12"));
            Assert.That(team.Forge.LastCreateIssue, Is.EqualTo(new ForgeCreateIssueCommand("Follow-up", "Do the rest.", 3)));
            Assert.That(team.Epics.Held(team.Mia)!.Number, Is.EqualTo(3));
            Assert.That(team.Applications.Stopped, Is.Empty);
        });
    }

    [Test]
    public async Task CreateTicket_refusesABlankTitle()
    {
        var team = await HoldingEpicAsync();
        await ConnectAsync(team);

        var result = await Tools(team).CreateTicket(team.Mia, "  ", "Do the rest.");

        Assert.That(result.Message, Does.Contain("title is required"));
    }

    [Test]
    public async Task CreateTicket_isRefusedWhenTheManagerHoldsNoEpic()
    {
        var team = await TaskTeamComposition.ComposeAsync(null);
        await ConnectAsync(team);

        var result = await Tools(team).CreateTicket(team.Mia, "Follow-up", "Do the rest.");

        Assert.That(result.Message, Does.Contain("You hold no epic"));
    }

    [Test]
    public async Task CreateTicket_isRefusedWhenTheHeldWorkIsNotAnEpic()
    {
        var team = await TaskTeamComposition.ComposeAsync(null);
        team.Epics.Seed(ServerDomain.Issue().Numbered(3).Identified("ticket:acme/widgets#3").Build());
        await team.Epics.TryTakeAsync(team.Mia, "ticket:acme/widgets#3", CancellationToken.None);
        await ConnectAsync(team);

        var result = await Tools(team).CreateTicket(team.Mia, "Follow-up", "Do the rest.");

        Assert.That(result.Message, Does.Contain("no connected host token"));
    }

    [Test]
    public async Task CreateTicket_isRefusedWhenTheHostDoesNotOpenTheTicket()
    {
        var team = await HoldingEpicAsync();
        await ConnectAsync(team);

        var result = await Tools(team).CreateTicket(team.Mia, "Follow-up", "Do the rest.");

        Assert.That(result.Message, Does.Contain("did not open the ticket"));
    }

    [Test]
    public async Task GetEpic_listsNoTicketsWhenTheHostCannotBeReached()
    {
        var team = await HoldingEpicAsync();
        await ConnectAsync(team);
        team.Forge.ListEpicTicketsFailure = new HttpRequestException("offline");

        var result = await Tools(team).GetEpic(team.Mia);
        var epic = (EpicBriefDto)result.Data!;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(epic.Tickets, Is.Empty);
        });
    }

    [Test]
    public async Task GetEpic_listsTicketsHangingOffTheEpic()
    {
        var team = await HoldingEpicAsync();
        await ConnectAsync(team);
        team.Forge.Issues =
        [
            new ForgeIssue("I-7", 7, "Say Ahoy", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/7", MilestoneNumber: 3),
            new ForgeIssue("I-8", 8, "Other epic", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/8", MilestoneNumber: 4),
        ];

        var result = await Tools(team).GetEpic(team.Mia);
        var epic = (EpicBriefDto)result.Data!;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(epic.Tickets.Select(ticket => ticket.Number), Is.EqualTo(new[] { 7 }));
            Assert.That(epic.Tickets.Single().Title, Is.EqualTo("Say Ahoy"));
        });
    }

    [Test]
    public async Task GetTask_describesTheHeldEpicToTheManager()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).GetTask(team.Mia);
        var brief = (TaskBriefDto)result.Data!;

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(brief.Role, Is.EqualTo("epicManager"));
            Assert.That(brief.Number, Is.EqualTo(3));
            Assert.That(brief.Next, Does.Contain("create_ticket"));
        });
    }

    [Test]
    public async Task GetTask_listsTicketsHangingOffTheEpic()
    {
        var team = await HoldingEpicAsync();
        await ConnectAsync(team);
        team.Forge.Issues =
        [
            new ForgeIssue("I-7", 7, "Say Ahoy", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://example.test/7", MilestoneNumber: 3),
        ];

        var result = await Tools(team).GetTask(team.Mia);
        var brief = (TaskBriefDto)result.Data!;

        Assert.That(brief.Body, Does.Contain("#7 Say Ahoy"));
    }

    [Test]
    public async Task SubmitEpicAssessment_recordsTheJudgementAndStopsTheManager()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).SubmitEpicAssessment(team.Mia, "COMPLETE");

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(team.Epics.Completed, Is.EqualTo(new[] { Epic.Id }));
            Assert.That(team.Applications.Stopped, Is.EqualTo(new[] { team.Mia }));
            Assert.That(team.Progress.Satisfied(team.Mia, RoleTerminationKind.EpicAssessed), Is.True);
        });
    }

    [Test]
    public async Task SubmitEpicAssessment_isRefusedToAReviewer()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).SubmitEpicAssessment(team.Lucy, "COMPLETE");

        Assert.That(result.Message, Does.Contain("Only an epic manager"));
    }

    [Test]
    public async Task SubmitEpicAssessment_recordsFollowUpTicketsAndStopsTheManager()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).SubmitEpicAssessment(team.Mia, "MORE_TICKETS");

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Message);
            Assert.That(result.Message, Does.Contain("Follow-up tickets"));
            Assert.That(team.Epics.Completed, Is.EqualTo(new[] { Epic.Id }));
            Assert.That(team.Applications.Stopped, Is.EqualTo(new[] { team.Mia }));
        });
    }

    [Test]
    public async Task SubmitEpicAssessment_refusesAnUnknownAssessment()
    {
        var team = await HoldingEpicAsync();

        var result = await Tools(team).SubmitEpicAssessment(team.Mia, "SHIP_IT");

        Assert.That(result.Message, Does.Contain("COMPLETE or MORE_TICKETS"));
    }

    [Test]
    public async Task SubmitEpicAssessment_isRefusedWhenTheManagerHoldsNoEpic()
    {
        var team = await TaskTeamComposition.ComposeAsync(null);

        var result = await Tools(team).SubmitEpicAssessment(team.Mia, "COMPLETE");

        Assert.That(result.Message, Does.Contain("You hold no epic"));
    }

    private static readonly AgentRoleDefinition Author = TeamRoles.For(TeamMemberKind.Author, null);
    private static readonly AgentRoleDefinition Reviewer = TeamRoles.For(TeamMemberKind.DevReviewer, null);
    private static readonly AssignedIssue Issue = ServerDomain.Issue().Titled("Say Ahoy").WithBody("In src/greeting.js replace Hello with Ahoy.").Build();
    private static readonly AssignedIssue Epic = ServerDomain.Issue()
        .Numbered(3)
        .Identified("epic:acme/widgets#3:pr:9")
        .Titled("Checkout that never forgets")
        .WithBody("A ticket in this epic landed as pull request #9.")
        .At("https://example.test/milestones/3")
        .Build();

    private static TaskMcpTools Tools(TaskTeam team) => new(team.Work);

    private static async Task<TaskTeam> HeldAsync()
    {
        var team = await TaskTeamComposition.ComposeAsync(null);
        team.Queue.Enqueue(new QueuedTask("1", "acme", "widgets", 1, "Say Ahoy", "In src/greeting.js replace Hello with Ahoy.", "https://example.test/1", DateTimeOffset.UnixEpoch));
        team.Queue.TryClaim(team.Bob, "acme", "widgets", "1");
        return team;
    }

    private static async Task<TaskTeam> InReviewAsync()
    {
        var team = await HeldAsync();
        await team.Pipeline.PrepareAsync(team.Bob, Author, Issue, CancellationToken.None);
        team.Git.Changes.Add(new GitChangeEntry("src/greeting.js", GitChangeStatus.Modified));
        await team.Pipeline.FinishAsync(team.Bob, Author, Issue, new LoopRunResultBuilder().StopReason("settled").Replying("Done.").Build(), CancellationToken.None);
        team.Queue.TryClaimReview(team.Lucy, TeamMemberKind.DevReviewer, "acme", "widgets", "1");
        return team;
    }

    private static async Task<TaskTeam> HoldingEpicAsync()
    {
        var team = await TaskTeamComposition.ComposeAsync(null);
        team.Epics.Seed(Epic);
        await team.Epics.TryTakeAsync(team.Mia, Epic.Id, CancellationToken.None);
        return team;
    }

    private static async Task ConnectAsync(TaskTeam team)
    {
        var saved = await team.Source.SaveAsync(
            new SaveTaskSourceTokenRequest(team.Mia, "github", "https://github.com", "mia-token"),
            CancellationToken.None);
        Assert.That(saved.StatusCode, Is.EqualTo(200), saved.Body?.ToString());
    }
}
