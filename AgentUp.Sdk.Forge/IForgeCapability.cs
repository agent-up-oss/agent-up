using AgentUp.Sdk.Common;

namespace AgentUp.Sdk.Forge;

/// <summary>
/// A repository-hosting module. Reads proposal state and performs the writes the
/// autonomous loop needs. It must not merge, and it must not write a protected ref.
/// </summary>
public interface IForgeCapability : ICapability
{
    /// <summary>Reads one issue by number, including a closed issue.</summary>
    async Task<ForgeIssue?> ReadIssueAsync(ForgeRequest request, int number, CancellationToken cancellationToken = default)
        => (await ListIssuesAsync(request, cancellationToken)).FirstOrDefault(issue => issue.Number == number);
    /// <summary>Closes an unmerged proposal. Unsupported hosts must not report a successful decline.</summary>
    Task CloseProposalAsync(ForgeRequest request, string number, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This host cannot close proposals.");

    ForgeHostConfiguration Host { get; }

    Task<ForgeHostSnapshot> ReadAsync(ForgeRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ForgeIssue>> ListAssignedAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Every open issue on the request's own repository, newest activity first. Assignment is not
    /// a filter here: a host that cannot assign to an agent still has issues worth picking, and
    /// the queue decides what is worked on rather than the host.
    /// </summary>
    Task<IReadOnlyList<ForgeIssue>> ListIssuesAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default);

    Task<ForgeProposal> OpenProposalAsync(
        ForgeRequest request,
        ForgeOpenProposalCommand command,
        CancellationToken cancellationToken = default);

    Task UpdateRefAsync(
        ForgeRequest request,
        ForgeUpdateRefCommand command,
        CancellationToken cancellationToken = default);

    Task CommentAsync(
        ForgeRequest request,
        ForgeCommentCommand command,
        CancellationToken cancellationToken = default);

    Task SubmitReviewAsync(
        ForgeRequest request,
        ForgeSubmitReviewCommand command,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Assigns an issue to the account <paramref name="login"/>: the team member that took the task.
    /// A host that cannot assign leaves the issue as it is.
    /// </summary>
    Task AssignIssueAsync(
        ForgeRequest request,
        int issueNumber,
        string login,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>
    /// Names <paramref name="login"/> as a reviewer the proposal is waiting on. A host that cannot
    /// request reviewers leaves the proposal as it is.
    /// </summary>
    Task RequestReviewAsync(
        ForgeRequest request,
        string proposalNumber,
        string login,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>
    /// Stores a file against an issue or proposal, such as a screenshot a review points at, and
    /// returns where a reader opens it. Null where the host offers no upload API.
    /// </summary>
    Task<ForgeAttachment?> AttachAsync(
        ForgeRequest request,
        string issueNumber,
        string fileName,
        string contentType,
        byte[] content,
        CancellationToken cancellationToken = default) => Task.FromResult<ForgeAttachment?>(null);

    /// <summary>
    /// The repositories <paramref name="token"/> can see on <paramref name="endpointUrl"/>,
    /// newest activity first. A host that cannot list them answers with none.
    /// </summary>
    Task<IReadOnlyList<ForgeRepository>> ListRepositoriesAsync(
        string token,
        string endpointUrl,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ForgeRepository>>([]);

    /// <summary>
    /// The open pull requests on the request's repository, with who was asked to review each one
    /// and the reviews already left. A host that cannot list them answers with none.
    /// </summary>
    Task<IReadOnlyList<ForgePullRequest>> ListPullRequestsAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ForgePullRequest>>([]);

    /// <summary>
    /// The conversation on issue or pull request <paramref name="number"/> of the request's
    /// repository, oldest first. Hosts number both from one sequence, so one call serves either.
    /// A host that cannot list comments answers with none.
    /// </summary>
    Task<IReadOnlyList<ForgeComment>> ListCommentsAsync(
        ForgeRequest request,
        int number,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ForgeComment>>([]);

    /// <summary>
    /// Whether <paramref name="token"/> can list repositories and read pull requests on
    /// <paramref name="endpointUrl"/>. A host that cannot check a token refuses it, so a token is
    /// never stored against a module that cannot say what the token is allowed to do.
    /// </summary>
    Task<ForgeTokenAccess> ReadTokenAccessAsync(
        string token,
        string endpointUrl,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new ForgeTokenAccess(false, false, "This host cannot check a personal access token."));

    /// <summary>
    /// Open epics on the request's repository: GitHub milestones, Forgejo milestones, and when
    /// the host offers them, Forgejo native epics. A host that cannot list them answers with none.
    /// </summary>
    Task<IReadOnlyList<ForgeEpic>> ListEpicsAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ForgeEpic>>([]);

    /// <summary>
    /// Issues hanging off epic or milestone <paramref name="epicNumber"/>, open and closed, each
    /// carrying the host's <c>state</c>. Pull requests are left out. A host that cannot list them
    /// answers with none.
    /// </summary>
    Task<IReadOnlyList<ForgeIssue>> ListEpicTicketsAsync(
        ForgeRequest request,
        int epicNumber,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ForgeIssue>>([]);

    /// <summary>
    /// Opens a ticket on the request's repository. <paramref name="command"/> may hang it on a
    /// milestone. Null when the host cannot create issues.
    /// </summary>
    Task<ForgeIssue?> CreateIssueAsync(
        ForgeRequest request,
        ForgeCreateIssueCommand command,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ForgeIssue?>(null);

    /// <summary>
    /// Recently merged pull requests on the request's repository, newest merge first. A host that
    /// cannot list them answers with none.
    /// </summary>
    Task<IReadOnlyList<ForgeMergedPullRequest>> ListMergedPullRequestsAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ForgeMergedPullRequest>>([]);
}
