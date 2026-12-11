using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class TeamRolePromptTests
{
    [TestCase("Looks right.\n\nVERDICT: APPROVE", TaskReviewVerdict.Approve, "Looks right.")]
    [TestCase("The test is wrong.\n**VERDICT: REQUEST_CHANGES**", TaskReviewVerdict.RequestChanges, "The test is wrong.")]
    [TestCase("verdict: request changes", TaskReviewVerdict.RequestChanges, "")]
    [TestCase("I could not find the URL.", TaskReviewVerdict.Comment, "I could not find the URL.")]
    [TestCase("It does what was asked. Therefore, the VERDICT is APPROVE.", TaskReviewVerdict.Approve, "It does what was asked.")]
    [TestCase("The VERDICT is not APPROVE.", TaskReviewVerdict.Comment, "The VERDICT is not APPROVE.")]
    public void ReviewVerdictText_readsTheLastVerdictLine(string reply, TaskReviewVerdict verdict, string body)
    {
        var (read, rest) = ReviewVerdictText.Read(reply);

        Assert.That((read, rest), Is.EqualTo((verdict, body)));
    }

    [TestCase(TeamMemberKind.Author, RoleTriggerKind.IssueAssigned, RoleTerminationKind.ProposalOpened)]
    [TestCase(TeamMemberKind.DevReviewer, RoleTriggerKind.ProposalAwaitingReview, RoleTerminationKind.ReviewSubmitted)]
    [TestCase(TeamMemberKind.PmReviewer, RoleTriggerKind.ProposalAwaitingReview, RoleTerminationKind.ReviewSubmitted)]
    [TestCase(TeamMemberKind.SecurityResearcher, RoleTriggerKind.ProposalAwaitingReview, RoleTerminationKind.ReviewSubmitted)]
    [TestCase(TeamMemberKind.EpicManager, RoleTriggerKind.EpicTicketMerged, RoleTerminationKind.EpicAssessed)]
    public void TeamRoles_giveEachMemberKindItsOwnRole(TeamMemberKind member, RoleTriggerKind trigger, RoleTerminationKind termination)
    {
        var role = TeamRoles.For(member, null);

        Assert.That((role.Trigger, role.Termination), Is.EqualTo((trigger, termination)));
    }

    [Test]
    public void TeamRoles_keepADeclaredRole()
    {
        var declared = new AgentRoleDefinition("Custom", [], RoleTriggerKind.IssueAssigned, RoleTerminationKind.ProposalOpened);

        Assert.That(TeamRoles.For(TeamMemberKind.DevReviewer, declared), Is.SameAs(declared));
    }

    [Test]
    public void Author_leadsWithTheIssueAndCarriesRequestedChanges()
    {
        var task = ReviewedTask() with { Stage = TaskStage.ChangesRequested };

        var prompt = TaskPrompts.Author(TeamRoles.For(TeamMemberKind.Author, null), task);

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.StartWith("Issue #3: Call the bell bronze"));
            Assert.That(prompt, Does.Contain("Rename the test too."));
            Assert.That(prompt, Does.Contain("Review (code):"));
            Assert.That(prompt, Does.Contain("Review (product):"));
            Assert.That(prompt, Does.Contain("Review (security):"));
            Assert.That(prompt, Does.Not.Contain("Fine by me."), "only the requests for changes are the author's to address");
            Assert.That(prompt, Does.Not.Contain("https://example.test/issues/3"), "a URL invites an agent to fetch instead of edit");
        });
    }

    [Test]
    public void EpicManager_leadsWithTheEpicAndNeverShowsCode()
    {
        var role = TeamRoles.For(TeamMemberKind.EpicManager, null);
        var epic = ServerDomain.Issue()
            .Numbered(4)
            .Identified("epic:harbor/storefront#4")
            .Titled("Checkout that never forgets")
            .WithBody("A ticket in this epic landed as pull request #9.")
            .At("https://example.test/milestones/4")
            .Build();

        var prompt = TaskPrompts.EpicManager(role, epic, ["http://127.0.0.1:5701/"]);

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.StartWith("Epic #4: Checkout that never forgets"));
            Assert.That(prompt, Does.Contain("http://127.0.0.1:5701/"));
            Assert.That(prompt, Does.Contain("get_epic"));
            Assert.That(prompt, Does.Not.Contain("```diff"));
        });
    }

    [Test]
    public void EpicManager_namesTheDeployedDomainsItsBranchAllowsAndOnlyThose()
    {
        var role = TeamRoles.For(TeamMemberKind.EpicManager, null);
        var epic = ServerDomain.Issue().Numbered(4).Titled("Checkout that never forgets").Build();

        var withDomains = TaskPrompts.EpicManager(role, epic, [], [ServerDomain.StagingDomain, ServerDomain.StagingApiDomain]);
        var without = TaskPrompts.EpicManager(role, epic, []);

        Assert.Multiple(() =>
        {
            Assert.That(withDomains, Does.Contain($"{ServerDomain.StagingDomain}, {ServerDomain.StagingApiDomain}"));
            Assert.That(without, Does.Not.Contain("deployed domains"));
        });
    }

    [Test]
    public void Reviewer_carriesTheDiffInlineAndCutsALongOne()
    {
        var role = TeamRoles.For(TeamMemberKind.DevReviewer, null);

        var small = TaskPrompts.Reviewer(role, ReviewedTask(), "-Brass\n+Bronze");
        var large = TaskPrompts.Reviewer(role, ReviewedTask(), new string('x', 20_000));

        Assert.Multiple(() =>
        {
            Assert.That(small, Does.Contain("```diff\n-Brass\n+Bronze\n```"));
            Assert.That(small, Does.EndWith("VERDICT: REQUEST_CHANGES."));
            Assert.That(large, Does.Contain("diff cut at 12000 characters"));
        });
    }

    [Test]
    public void Commit_namesTheIssueOnTheFirstRevisionAndTheReviewAfter()
    {
        var first = ReviewedTask() with { Proposal = null };

        Assert.Multiple(() =>
        {
            Assert.That(TaskPrompts.Commit(first, "Renamed it."), Is.EqualTo("Call the bell bronze (#3)\n\nRenamed it."));
            Assert.That(TaskPrompts.Commit(ReviewedTask(), null), Is.EqualTo("Address review of #3 (revision 2)"));
            Assert.That(TaskPrompts.ProposalBody(first, null), Is.EqualTo("Closes #3."));
        });
    }

    [Test]
    public void SecurityReviewer_names_the_running_revision_and_its_only_usable_addresses()
    {
        var role = TeamRoles.For(TeamMemberKind.SecurityResearcher, null);

        var prompt = TaskPrompts.SecurityReviewer(role, ReviewedTask(), ["http://127.0.0.1:10001/"]);

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.StartWith("Attack the change for issue #3: Call the bell bronze"));
            Assert.That(prompt, Does.Contain("http://127.0.0.1:10001/ - that is the only target your security tools accept"));
            Assert.That(prompt, Does.Contain("VERDICT:"));
            Assert.That(prompt, Does.Not.Contain("```diff"));
        });
    }

    [TestCase(TeamMemberKind.DevReviewer, "devReviewer")]
    [TestCase(TeamMemberKind.PmReviewer, "pmReviewer")]
    [TestCase(TeamMemberKind.SecurityResearcher, "securityResearcher")]
    public void ReviewKindNames_roundTrip(TeamMemberKind member, string name)
    {
        Assert.Multiple(() =>
        {
            Assert.That(TeamRoles.ReviewKindName(member), Is.EqualTo(name));
            Assert.That(TeamRoles.ReviewKindFromName(name), Is.EqualTo(member));
        });
    }

    [Test]
    public void Reviews_offers_the_proposal_queue_to_the_three_reviewer_kinds_only()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                new[] { TeamMemberKind.DevReviewer, TeamMemberKind.PmReviewer, TeamMemberKind.SecurityResearcher }
                    .All(TeamRoles.Reviews),
                Is.True);
            Assert.That(TeamRoles.Reviews(TeamMemberKind.Author), Is.False);
            Assert.That(TeamRoles.Reviews(TeamMemberKind.EpicManager), Is.False);
        });
    }

    private static QueuedTask ReviewedTask() => new(
        "3", "harbor", "storefront", 3, "Call the bell bronze", "In src/catalog.js replace Brass with Bronze.",
        "https://example.test/issues/3", DateTimeOffset.UnixEpoch,
        HeldByWorkspaceId: "bob",
        Stage: TaskStage.InReview,
        Proposal: ServerDomain.TaskProposal().Numbered("4").At("https://example.test/pulls/4").From("agent-up/issue-3").Build(),
        Reviews:
        [
            new TaskReview("lucy", TaskReviewVerdict.RequestChanges, 1, "Rename the test too."),
            new TaskReview("hector", TaskReviewVerdict.Approve, 1, "Fine by me."),
            new TaskReview("pm", TaskReviewVerdict.RequestChanges, 1, "The empty state is confusing.", Kind: TeamMemberKind.PmReviewer),
            new TaskReview("sec", TaskReviewVerdict.RequestChanges, 1, "The login is brute-forceable.", Kind: TeamMemberKind.SecurityResearcher)
        ]);
}
