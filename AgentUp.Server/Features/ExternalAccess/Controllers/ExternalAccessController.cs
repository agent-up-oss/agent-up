using AgentUp.Server.Features.ExternalAccess.Services;

namespace AgentUp.Server.Features.ExternalAccess.Controllers;

/// <summary>
/// Slice boundary the Browser, Desktop applications, and Agents slices use to ask what an epic
/// manager may reach outside the Server host. Every answer for any other member kind is "nothing".
/// </summary>
public sealed class ExternalAccessController(ExternalAccessService access)
{
    public bool HasExternalAccess(string workspaceId) => access.HasExternalAccess(workspaceId);

    public string? BrowserProxy(string workspaceId) => access.BrowserProxy(workspaceId);

    public IReadOnlyDictionary<string, string> ProcessEnvironment(string workspaceId) => access.ProcessEnvironment(workspaceId);

    public async Task<IReadOnlyList<string>> AllowedDomainsAsync(string workspaceId, CancellationToken cancellationToken) =>
        (await access.AllowlistAsync(workspaceId, cancellationToken)).Domains;

    public Task<string?> NavigationRefusalAsync(string workspaceId, string host, CancellationToken cancellationToken) =>
        access.NavigationRefusalAsync(workspaceId, host, cancellationToken);
}
