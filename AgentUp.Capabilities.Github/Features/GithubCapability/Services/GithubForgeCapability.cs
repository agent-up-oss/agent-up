using AgentUp.Capabilities.Github.Features.GithubCapability.Providers;
using AgentUp.Sdk.Common;
using AgentUp.Sdk.Forge;

namespace AgentUp.Capabilities.Github.Features.GithubCapability.Services;

public sealed class GithubForgeCapability : IForgeCapability
{
    public Task<ForgeIssue?> ReadIssueAsync(ForgeRequest request, int number, CancellationToken cancellationToken = default)
        => _api.ReadIssueAsync(request, number, cancellationToken);
    public const string PackageId = "github";
    public const string PackageVersion = "1.0.0";

    private readonly GithubApiProvider _api;

    public GithubForgeCapability()
        : this(new GithubHostConfigurationProvider().Read())
    {
    }

    public GithubForgeCapability(ForgeHostConfiguration host)
        : this(new GithubApiProvider(apiBaseUrl: host.ApiBaseUrl), host)
    {
    }

    public GithubForgeCapability(HttpMessageHandler handler, ForgeHostConfiguration? host = null)
        : this(
            new GithubApiProvider(handler, (host ??= new GithubHostConfigurationProvider().Read()).ApiBaseUrl),
            host)
    {
    }

    public GithubForgeCapability(GithubApiProvider api, ForgeHostConfiguration? host = null)
    {
        _api = api;
        Host = host ?? new GithubHostConfigurationProvider().Read();
    }

    public CapabilityIdentity Identity { get; } = new(PackageId, PackageVersion, "GitHub", "agent-up");

    public string Kind => CapabilityKind.Forge;

    /// <summary>A forge talks HTTP to its host and runs nothing on the Server host.</summary>
    public IReadOnlyList<CapabilitySoftware> Software { get; } = [];

    public IReadOnlyList<CapabilitySettingSpec> Settings { get; } = [];

    public ForgeHostConfiguration Host { get; }

    public Task<ForgeHostSnapshot> ReadAsync(ForgeRequest request, CancellationToken cancellationToken = default)
        => _api.ReadAsync(request, cancellationToken);

    public Task<IReadOnlyList<ForgeIssue>> ListAssignedAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
        => _api.ListAssignedAsync(request, cancellationToken);

    public Task<IReadOnlyList<ForgeIssue>> ListIssuesAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
        => _api.ListIssuesAsync(request, cancellationToken);

    public Task<ForgeProposal> OpenProposalAsync(
        ForgeRequest request,
        ForgeOpenProposalCommand command,
        CancellationToken cancellationToken = default)
        => _api.OpenProposalAsync(request, command, cancellationToken);

    public Task UpdateRefAsync(
        ForgeRequest request,
        ForgeUpdateRefCommand command,
        CancellationToken cancellationToken = default)
        => _api.UpdateRefAsync(request, command, cancellationToken);

    public Task CommentAsync(
        ForgeRequest request,
        ForgeCommentCommand command,
        CancellationToken cancellationToken = default)
        => _api.CommentAsync(request, command, cancellationToken);

    public Task SubmitReviewAsync(
        ForgeRequest request,
        ForgeSubmitReviewCommand command,
        CancellationToken cancellationToken = default)
        => _api.SubmitReviewAsync(request, command, cancellationToken);

    public Task AssignIssueAsync(ForgeRequest request, int issueNumber, string login, CancellationToken cancellationToken = default)
        => _api.AssignIssueAsync(request, issueNumber, login, cancellationToken);

    public Task RequestReviewAsync(ForgeRequest request, string proposalNumber, string login, CancellationToken cancellationToken = default)
        => _api.RequestReviewAsync(request, proposalNumber, login, cancellationToken);

    public Task CloseProposalAsync(ForgeRequest request, string number, CancellationToken cancellationToken = default)
        => _api.CloseProposalAsync(request, number, cancellationToken);

    public Task<IReadOnlyList<ForgeRepository>> ListRepositoriesAsync(
        string token,
        string endpointUrl,
        CancellationToken cancellationToken = default)
        => _api.ListRepositoriesAsync(token, endpointUrl, cancellationToken);

    public Task<IReadOnlyList<ForgePullRequest>> ListPullRequestsAsync(ForgeRequest request, CancellationToken cancellationToken = default)
        => _api.ListPullRequestsAsync(request, cancellationToken);

    public Task<IReadOnlyList<ForgeComment>> ListCommentsAsync(ForgeRequest request, int number, CancellationToken cancellationToken = default)
        => _api.ListCommentsAsync(request, number, cancellationToken);

    public Task<ForgeTokenAccess> ReadTokenAccessAsync(
        string token,
        string endpointUrl,
        CancellationToken cancellationToken = default)
        => _api.ReadTokenAccessAsync(token, endpointUrl, cancellationToken);

    public Task<IReadOnlyList<ForgeEpic>> ListEpicsAsync(ForgeRequest request, CancellationToken cancellationToken = default)
        => _api.ListEpicsAsync(request, cancellationToken);

    public Task<IReadOnlyList<ForgeIssue>> ListEpicTicketsAsync(
        ForgeRequest request,
        int epicNumber,
        CancellationToken cancellationToken = default)
        => _api.ListEpicTicketsAsync(request, epicNumber, cancellationToken);

    public Task<ForgeIssue?> CreateIssueAsync(
        ForgeRequest request,
        ForgeCreateIssueCommand command,
        CancellationToken cancellationToken = default)
        => _api.CreateIssueAsync(request, command, cancellationToken);

    public Task<IReadOnlyList<ForgeMergedPullRequest>> ListMergedPullRequestsAsync(
        ForgeRequest request,
        CancellationToken cancellationToken = default)
        => _api.ListMergedPullRequestsAsync(request, cancellationToken);
}
