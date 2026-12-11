using AgentUp.Sdk.Common;

namespace AgentUp.Sdk.Forge.Tests.Features.ForgeSdk.Unit;

/// <summary>
/// The writes a team needs beyond the original contract have defaults, so a host module that
/// cannot assign, request a reviewer, or store a file still loads and simply does none of them.
/// </summary>
[TestFixture]
public sealed class ForgeCapabilityDefaultsTests
{
    [Test]
    public async Task A_host_without_direct_issue_reads_falls_back_to_its_issue_list()
    {
        IForgeCapability forge = new MinimalForge();
        Assert.That(await forge.ReadIssueAsync(new ForgeRequest("token", "acme", "widgets", "main"), 301), Is.Null);
    }

    [Test]
    public async Task Unsupported_proposal_closure_is_not_reported_as_success()
    {
        IForgeCapability forge = new MinimalForge();
        await Assert.ThrowsAsync<NotSupportedException>(() => forge.CloseProposalAsync(new ForgeRequest("token", "acme", "widgets", "main"), "7"));
    }

    [Test]
    public async Task A_host_without_team_writes_leaves_issues_and_proposals_as_they_are()
    {
        IForgeCapability forge = new MinimalForge();
        var request = new ForgeRequest("token", "acme", "widgets", "main");

        await forge.AssignIssueAsync(request, 3, "bob");
        await forge.RequestReviewAsync(request, "7", "hector");
        var attachment = await forge.AttachAsync(request, "7", "shot.png", "image/png", [1, 2, 3]);

        Assert.That(attachment, Is.Null, "no upload API means no link to put in a comment");
    }

    [Test]
    public async Task A_host_that_cannot_read_a_token_denies_it_and_lists_nothing()
    {
        IForgeCapability forge = new MinimalForge();

        var access = await forge.ReadTokenAccessAsync("token", "https://github.com");
        var repositories = await forge.ListRepositoriesAsync("token", "https://github.com");
        var pulls = await forge.ListPullRequestsAsync(new ForgeRequest("token", "acme", "widgets", "main"));

        Assert.Multiple(() =>
        {
            Assert.That(access.CanListRepositories, Is.False);
            Assert.That(access.CanReadPullRequests, Is.False);
            Assert.That(access.Detail, Does.Contain("personal access token"));
            Assert.That(repositories, Is.Empty);
            Assert.That(pulls, Is.Empty);
        });
    }

    [Test]
    public async Task A_host_without_epics_lists_none_and_cannot_open_a_ticket()
    {
        IForgeCapability forge = new MinimalForge();
        var request = new ForgeRequest("token", "acme", "widgets", "main");
        var epics = await forge.ListEpicsAsync(request);
        var tickets = await forge.ListEpicTicketsAsync(request, 3);
        var created = await forge.CreateIssueAsync(request, new ForgeCreateIssueCommand("Follow-up", ""));
        var pulls = await forge.ListMergedPullRequestsAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(epics, Is.Empty);
            Assert.That(tickets, Is.Empty);
            Assert.That(created, Is.Null);
            Assert.That(pulls, Is.Empty);
        });
    }

    [Test]
    public async Task A_host_that_cannot_list_comments_answers_with_an_empty_conversation()
    {
        IForgeCapability forge = new MinimalForge();

        var comments = await forge.ListCommentsAsync(new ForgeRequest("token", "acme", "widgets", "main"), 57);

        Assert.That(comments, Is.Empty);
    }

    [Test]
    public void An_issue_read_before_labels_existed_has_none_and_no_comments()
    {
        var issue = new ForgeIssue("1", 57, "Cart", "", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "https://host/57");

        Assert.That((issue.Labels, issue.Author, issue.Comments), Is.EqualTo(((IReadOnlyList<ForgeLabel>?)null, (string?)null, 0)));
    }

    [Test]
    public void A_review_can_carry_findings_at_code_locations()
    {
        var review = new ForgeSubmitReviewCommand("7", "Two things.", "REQUEST_CHANGES",
            [new ForgeReviewComment("src/greeting.js", 1, "Keep the comma."), new ForgeReviewComment("test/page.test.js", 8, "Assert the new headline.")]);

        Assert.That(review.Comments!.Select(comment => $"{comment.Path}:{comment.Line}"), Is.EqualTo(new[] { "src/greeting.js:1", "test/page.test.js:8" }));
    }

    private sealed class MinimalForge : IForgeCapability
    {
        public CapabilityIdentity Identity { get; } = new("minimal", "1.0.0", "Minimal", "test");

        public string Kind => CapabilityKind.Forge;

        public IReadOnlyList<CapabilitySoftware> Software { get; } = [];

        public IReadOnlyList<CapabilitySettingSpec> Settings { get; } = [];

        public ForgeHostConfiguration Host { get; } = new("https://host.test/api/", "", "");

        public Task<ForgeHostSnapshot> ReadAsync(ForgeRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new ForgeHostSnapshot(null, [], [], null));

        public Task<IReadOnlyList<ForgeIssue>> ListAssignedAsync(ForgeRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ForgeIssue>>([]);

        public Task<IReadOnlyList<ForgeIssue>> ListIssuesAsync(ForgeRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ForgeIssue>>([]);

        public Task<ForgeProposal> OpenProposalAsync(ForgeRequest request, ForgeOpenProposalCommand command, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task UpdateRefAsync(ForgeRequest request, ForgeUpdateRefCommand command, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task CommentAsync(ForgeRequest request, ForgeCommentCommand command, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SubmitReviewAsync(ForgeRequest request, ForgeSubmitReviewCommand command, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
