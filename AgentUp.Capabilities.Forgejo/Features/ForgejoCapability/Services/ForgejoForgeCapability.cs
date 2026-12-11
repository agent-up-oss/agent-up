using AgentUp.Capabilities.Forgejo.Features.ForgejoCapability.Providers;
using AgentUp.Sdk.Common;
using AgentUp.Sdk.Forge;

namespace AgentUp.Capabilities.Forgejo.Features.ForgejoCapability.Services;

public sealed class ForgejoForgeCapability : IForgeCapability
{
    public Task<ForgeIssue?> ReadIssueAsync(ForgeRequest request, int number, CancellationToken cancellationToken = default)
        => _api.ReadIssueAsync(request, number, cancellationToken);
    public const string PackageId = "forgejo";
    public const string PackageVersion = "1.0.0";

    private readonly ForgejoApiProvider _api;

    public ForgejoForgeCapability()
        : this(new ForgejoHostConfigurationProvider().Read())
    {
    }

    public ForgejoForgeCapability(ForgeHostConfiguration host)
        : this(new ForgejoApiProvider(apiBaseUrl: host.ApiBaseUrl), host)
    {
    }

    public ForgejoForgeCapability(HttpMessageHandler handler, ForgeHostConfiguration? host = null)
        : this(
            new ForgejoApiProvider(handler, (host ??= new ForgejoHostConfigurationProvider().Read()).ApiBaseUrl),
            host)
    {
    }

    public ForgejoForgeCapability(ForgejoApiProvider api, ForgeHostConfiguration? host = null)
    {
        _api = api;
        Host = host ?? new ForgejoHostConfigurationProvider().Read();
    }

    public CapabilityIdentity Identity { get; } = new(PackageId, PackageVersion, "Forgejo", "agent-up");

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

    public Task<ForgeAttachment?> AttachAsync(
        ForgeRequest request,
        string issueNumber,
        string fileName,
        string contentType,
        byte[] content,
        CancellationToken cancellationToken = default)
        => _api.AttachAsync(request, issueNumber, fileName, contentType, content, cancellationToken);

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
