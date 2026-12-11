using AgentUp.Sdk.Common;
using AgentUp.Sdk.Forge;

namespace AgentUp.Server.Tests.Support;

internal sealed class StubForgeCapability : IForgeCapability
{
    public Action? BeforePullRead { get; set; }
    public List<string> ClosedProposals { get; } = [];
    public Exception? CloseFailure { get; set; }
    public Task CloseProposalAsync(ForgeRequest request, string number, CancellationToken cancellationToken = default)
    {
        if (CloseFailure is not null) throw CloseFailure;
        LastToken = request.Token;
        ClosedProposals.Add(number);
        return Task.CompletedTask;
    }

    public CapabilityIdentity Identity { get; init; } = new("github", "1.0.0", "GitHub", "agent-up");

    public string Kind => CapabilityKind.Forge;

    public IReadOnlyList<CapabilitySoftware> Software { get; } = [];

    public IReadOnlyList<CapabilitySettingSpec> Settings { get; } = [];

    public ForgeHostConfiguration Host { get; init; } = new(
        "https://example.test/api/",
        "https://example.test/login/oauth/authorize",
        "https://example.test/login/oauth/access_token");

    public ForgeHostSnapshot Snapshot { get; set; } = new(null, [], [], null);

    /// <summary>The account each credential acts as, by token; a token not listed has no account.</summary>
    public Dictionary<string, string> Accounts { get; } = new(StringComparer.Ordinal);

    public List<string> ReadBranches { get; } = [];

    public IReadOnlyList<ForgeIssue> Assigned { get; init; } = [];

    public IReadOnlyList<ForgeIssue> Issues { get; set; } = [];

    public ForgeTokenAccess TokenAccess { get; init; } = new(true, true, null);

    public IReadOnlyList<ForgeRepository> Repositories { get; init; } = [];

    public IReadOnlyList<ForgePullRequest> PullRequests { get; set; } = [];

    public IReadOnlyList<ForgeEpic> Epics { get; set; } = [];

    public IReadOnlyList<ForgeMergedPullRequest> MergedPulls { get; set; } = [];

    public ForgeIssue? CreatedIssue { get; set; }

    public ForgeCreateIssueCommand? LastCreateIssue { get; private set; }

    public Exception? ReadFailure { get; set; }

    public Exception? ListAssignedFailure { get; init; }

    public Exception? ListIssuesFailure { get; init; }

    public Exception? TokenAccessFailure { get; init; }

    public Exception? ListRepositoriesFailure { get; init; }

    public Exception? ListPullRequestsFailure { get; init; }

    public IReadOnlyList<ForgeComment> Comments { get; init; } = [];

    public Exception? ListCommentsFailure { get; init; }

    public Exception? ListEpicsFailure { get; init; }

    public Exception? ListEpicTicketsFailure { get; set; }

    public Exception? ListMergedPullsFailure { get; init; }

    public Exception? CreateIssueFailure { get; set; }

    public int? LastCommentNumber { get; private set; }

    public Exception? UpdateRefFailure { get; init; }

    public ForgeProposal? Opened { get; init; }

    public int UpdateRefCalls { get; private set; }

    public int CommentCalls { get; private set; }

    public int ReviewCalls { get; private set; }

    public string? LastReadToken { get; private set; }

    public string? LastToken { get; private set; }

    public string? LastEndpointUrl { get; private set; }

    public Task<ForgeHostSnapshot> ReadAsync(ForgeRequest request, CancellationToken cancellationToken = default)
    {
        LastReadToken = request.Token;
        ReadBranches.Add(request.Branch);
        var snapshot = Accounts.TryGetValue(request.Token, out var login)
            ? Snapshot with { Account = new ForgeAccount(login, login, false, $"https://example.test/{login}") }
            : Snapshot;
        return ReadFailure is not null
            ? Task.FromException<ForgeHostSnapshot>(ReadFailure)
            : Task.FromResult(snapshot);
    }

    public Task<IReadOnlyList<ForgeIssue>> ListAssignedAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
        => ListAssignedFailure is not null
            ? Task.FromException<IReadOnlyList<ForgeIssue>>(ListAssignedFailure)
            : Task.FromResult(Assigned);

    public Task<ForgeTokenAccess> ReadTokenAccessAsync(
        string token,
        string endpointUrl,
        CancellationToken cancellationToken = default)
    {
        LastToken = token;
        LastEndpointUrl = endpointUrl;
        return TokenAccessFailure is not null
            ? Task.FromException<ForgeTokenAccess>(TokenAccessFailure)
            : Task.FromResult(TokenAccess);
    }

    public Task<IReadOnlyList<ForgeRepository>> ListRepositoriesAsync(
        string token,
        string endpointUrl,
        CancellationToken cancellationToken = default)
    {
        LastToken = token;
        LastEndpointUrl = endpointUrl;
        return ListRepositoriesFailure is not null
            ? Task.FromException<IReadOnlyList<ForgeRepository>>(ListRepositoriesFailure)
            : Task.FromResult(Repositories);
    }

    public Task<IReadOnlyList<ForgeComment>> ListCommentsAsync(ForgeRequest request, int number, CancellationToken cancellationToken = default)
    {
        LastToken = request.Token;
        LastCommentNumber = number;
        return ListCommentsFailure is not null
            ? Task.FromException<IReadOnlyList<ForgeComment>>(ListCommentsFailure)
            : Task.FromResult(Comments);
    }

    public Task<IReadOnlyList<ForgePullRequest>> ListPullRequestsAsync(ForgeRequest request, CancellationToken cancellationToken = default)
    {
        BeforePullRead?.Invoke();
        LastToken = request.Token;
        LastEndpointUrl = request.EndpointUrl;
        return ListPullRequestsFailure is not null
            ? Task.FromException<IReadOnlyList<ForgePullRequest>>(ListPullRequestsFailure)
            : Task.FromResult(PullRequests);
    }

    public Task<IReadOnlyList<ForgeIssue>> ListIssuesAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
    {
        LastToken = request.Token;
        LastEndpointUrl = request.EndpointUrl;
        return ListIssuesFailure is not null
            ? Task.FromException<IReadOnlyList<ForgeIssue>>(ListIssuesFailure)
            : Task.FromResult(Issues);
    }

    public Task<IReadOnlyList<ForgeEpic>> ListEpicsAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
    {
        LastToken = request.Token;
        LastEndpointUrl = request.EndpointUrl;
        return ListEpicsFailure is not null
            ? Task.FromException<IReadOnlyList<ForgeEpic>>(ListEpicsFailure)
            : Task.FromResult(Epics);
    }

    public Task<IReadOnlyList<ForgeIssue>> ListEpicTicketsAsync(
        ForgeRequest request,
        int epicNumber,
        CancellationToken cancellationToken = default)
    {
        LastToken = request.Token;
        LastEndpointUrl = request.EndpointUrl;
        return ListEpicTicketsFailure is not null
            ? Task.FromException<IReadOnlyList<ForgeIssue>>(ListEpicTicketsFailure)
            : Task.FromResult<IReadOnlyList<ForgeIssue>>(Issues
                .Where(issue => issue.MilestoneNumber == epicNumber)
                .ToArray());
    }

    public Task<ForgeIssue?> CreateIssueAsync(
        ForgeRequest request,
        ForgeCreateIssueCommand command,
        CancellationToken cancellationToken = default)
    {
        LastToken = request.Token;
        LastEndpointUrl = request.EndpointUrl;
        LastCreateIssue = command;
        return CreateIssueFailure is not null
            ? Task.FromException<ForgeIssue?>(CreateIssueFailure)
            : Task.FromResult(CreatedIssue);
    }

    public Task<IReadOnlyList<ForgeMergedPullRequest>> ListMergedPullRequestsAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
    {
        LastToken = request.Token;
        LastEndpointUrl = request.EndpointUrl;
        return ListMergedPullsFailure is not null
            ? Task.FromException<IReadOnlyList<ForgeMergedPullRequest>>(ListMergedPullsFailure)
            : Task.FromResult(MergedPulls);
    }

    public Task<ForgeProposal> OpenProposalAsync(
        ForgeRequest request,
        ForgeOpenProposalCommand command,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Opened ?? new ForgeProposal("1", "42", command.Title, "https://example.test/42", command.HeadRef, command.BaseRef, "open"));

    public Task UpdateRefAsync(ForgeRequest request, ForgeUpdateRefCommand command, CancellationToken cancellationToken = default)
    {
        if (UpdateRefFailure is not null)
            return Task.FromException(UpdateRefFailure);
        UpdateRefCalls++;
        return Task.CompletedTask;
    }

    public Task CommentAsync(ForgeRequest request, ForgeCommentCommand command, CancellationToken cancellationToken = default)
    {
        CommentCalls++;
        return Task.CompletedTask;
    }

    public Task SubmitReviewAsync(ForgeRequest request, ForgeSubmitReviewCommand command, CancellationToken cancellationToken = default)
    {
        ReviewCalls++;
        LastReview = command;
        return Task.CompletedTask;
    }

    public ForgeSubmitReviewCommand? LastReview { get; private set; }

    /// <summary>Every write that names a team member, as "token: issue/proposal -> login".</summary>
    public List<string> TeamWrites { get; } = [];

    public ForgeAttachment? Attachment { get; set; }

    public Task AssignIssueAsync(ForgeRequest request, int issueNumber, string login, CancellationToken cancellationToken = default)
    {
        TeamWrites.Add($"{request.Token}: assign #{issueNumber} -> {login}");
        return Task.CompletedTask;
    }

    public Task RequestReviewAsync(ForgeRequest request, string proposalNumber, string login, CancellationToken cancellationToken = default)
    {
        TeamWrites.Add($"{request.Token}: review !{proposalNumber} -> {login}");
        return Task.CompletedTask;
    }

    public Task<ForgeAttachment?> AttachAsync(ForgeRequest request, string issueNumber, string fileName, string contentType, byte[] content, CancellationToken cancellationToken = default)
    {
        TeamWrites.Add($"{request.Token}: attach {fileName} to {issueNumber}");
        return Task.FromResult(Attachment);
    }
}
