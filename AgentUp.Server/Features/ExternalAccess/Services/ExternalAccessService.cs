using System.Collections.Concurrent;
using System.Net;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.ExternalAccess.Interfaces;
using AgentUp.Server.Features.ExternalAccess.Models;
using AgentUp.Server.Features.Git.Controllers;
using AgentUp.Server.Features.Workspaces.Controllers;

namespace AgentUp.Server.Features.ExternalAccess.Services;

/// <summary>
/// What an epic manager may reach outside the Server host, and the fence that holds it there.
/// Only an epic manager has external access, and only to the domains its checked-out branch
/// commits under <c>epicManager.allowedDomains</c>: the epic manager cannot write the repository,
/// so the list is whatever was reviewed and merged. Every other member kind gets nothing from
/// this slice, which leaves its sandbox and its browser exactly as they were.
///
/// An epic manager's browser and hosted desktop applications go through a per-workspace
/// loopback proxy that admits the allowlisted domains and this workspace's own HTTP application
/// ports, and nothing else.
/// </summary>
public sealed class ExternalAccessService(
    TeamMemberController members,
    GitQueryController git,
    WorkspaceQueryController workspaces,
    IEgressProxyFactory proxies,
    IExternalHostResolver resolver,
    IServerAddressProvider serverAddresses,
    TimeProvider? clock = null) : IAsyncDisposable
{
    private const int HttpsPort = 443;
    private static readonly TimeSpan AllowlistLifetime = TimeSpan.FromSeconds(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<IEgressProxy>> _proxies = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (DateTimeOffset ReadAt, ExternalDomainAllowlist Allowlist)> _allowlists = new(StringComparer.Ordinal);

    public bool HasExternalAccess(string workspaceId) =>
        members.Describe(workspaceId)?.Kind == TeamMemberKind.EpicManager;

    /// <summary>The proxy an epic manager's browser must use, or null for every other member.</summary>
    public string? BrowserProxy(string workspaceId) =>
        HasExternalAccess(workspaceId) ? Proxy(workspaceId).Address : null;

    /// <summary>
    /// Proxy variables for a hosted application an epic manager validates; empty for every other
    /// member. Loopback is not exempted, so the application reaches this workspace's own ports
    /// through the same fence.
    /// </summary>
    public IReadOnlyDictionary<string, string> ProcessEnvironment(string workspaceId)
    {
        if (!HasExternalAccess(workspaceId))
            return new Dictionary<string, string>();
        var address = Proxy(workspaceId).Address;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HTTP_PROXY"] = address,
            ["HTTPS_PROXY"] = address,
            ["ALL_PROXY"] = address,
            ["http_proxy"] = address,
            ["https_proxy"] = address,
            ["all_proxy"] = address,
            ["NO_PROXY"] = string.Empty,
            ["no_proxy"] = string.Empty
        };
    }

    /// <summary>The epic manager's allowlist as its branch commits it; empty for every other member.</summary>
    public async Task<ExternalDomainAllowlist> AllowlistAsync(string workspaceId, CancellationToken cancellationToken)
    {
        if (!HasExternalAccess(workspaceId))
            return ExternalDomainAllowlist.Empty;
        var now = _clock.GetUtcNow();
        if (_allowlists.TryGetValue(workspaceId, out var cached) && now - cached.ReadAt < AllowlistLifetime)
            return cached.Allowlist;
        var committed = await git.ReadCommittedFileAsync(workspaceId, ExternalDomainAllowlist.FileName, cancellationToken);
        var allowlist = ExternalDomainAllowlist.Parse(committed);
        _allowlists[workspaceId] = (now, allowlist);
        return allowlist;
    }

    /// <summary>Null when the browser may open <paramref name="host"/>; otherwise why not.</summary>
    public async Task<string?> NavigationRefusalAsync(string workspaceId, string host, CancellationToken cancellationToken)
    {
        if (!HasExternalAccess(workspaceId))
            return "only this workspace's allocated local application ports are allowed.";
        var allowlist = await AllowlistAsync(workspaceId, cancellationToken);
        if (allowlist.Allows(host))
            return null;
        var detail = allowlist.Errors.Count == 0 ? string.Empty : $" Ignored entries: {string.Join(" ", allowlist.Errors)}";
        return $"'{host}' is not in {ExternalDomainAllowlist.Section}.{ExternalDomainAllowlist.Key} of the agent-up.json committed on this workspace's branch.{detail}";
    }

    /// <summary>
    /// Whether one proxy connection may open, and to which addresses. A <paramref name="tunnel"/>
    /// to an external host must be HTTPS on port 443: the proxy cannot read inside a tunnel, and a
    /// plain-HTTP tunnel would let the client name any site on a shared edge in its own Host header.
    /// Plain HTTP is forwarded as a request instead, with its Host held to the allowlisted name.
    /// </summary>
    public async ValueTask<EgressDecision> AuthorizeAsync(string workspaceId, string host, int port, bool tunnel, CancellationToken cancellationToken)
    {
        if (!HasExternalAccess(workspaceId))
            return EgressDecision.Refuse("This workspace's team member has no external access.");
        if (EgressAddressRules.IsLoopbackName(host))
            return AuthorizeLoopback(workspaceId, host, port);

        var allowlist = await AllowlistAsync(workspaceId, cancellationToken);
        if (!allowlist.Allows(host))
            return EgressDecision.Refuse($"{host} is not an allowed domain for this epic manager.");
        if (tunnel && port != HttpsPort)
            return EgressDecision.Refuse($"A tunnel to {host} must be HTTPS on port {HttpsPort}; send plain HTTP as a proxied request instead.");
        var addresses = await resolver.ResolveAsync(host, cancellationToken);
        if (addresses.Count == 0)
            return EgressDecision.Refuse($"{host} does not resolve on the Server host.");
        if (addresses.Any(address => !EgressAddressRules.IsExternal(address) || serverAddresses.IsServerAddress(address)))
            return EgressDecision.Refuse($"{host} resolves to the Server host itself or to a loopback or link-local address, which an external domain may not.");
        return EgressDecision.Allow(addresses);
    }

    private EgressDecision AuthorizeLoopback(string workspaceId, string host, int port)
    {
        var allocated = (workspaces.GetById(workspaceId)?.Applications ?? [])
            .SelectMany(application => application.AllocatedPorts)
            .Where(entry => string.Equals(entry.Protocol, "http", StringComparison.OrdinalIgnoreCase))
            .Any(entry => entry.AllocatedPort == port);
        if (!allocated)
            return EgressDecision.Refuse($"Port {port} is not allocated to an HTTP application in this workspace.");
        var address = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? literal : IPAddress.Loopback;
        return EgressDecision.Allow([address]);
    }

    private IEgressProxy Proxy(string workspaceId) =>
        _proxies.GetOrAdd(workspaceId, id => new Lazy<IEgressProxy>(
            () => proxies.Start((host, port, tunnel, ct) => AuthorizeAsync(id, host, port, tunnel, ct)))).Value;

    public async ValueTask DisposeAsync()
    {
        foreach (var proxy in _proxies.Values.Where(entry => entry.IsValueCreated))
            await proxy.Value.DisposeAsync();
        _proxies.Clear();
    }
}
