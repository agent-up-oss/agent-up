using System.Net;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Services;
using AgentUp.Server.Features.ExternalAccess.Controllers;
using AgentUp.Server.Features.ExternalAccess.Interfaces;
using AgentUp.Server.Features.ExternalAccess.Models;
using AgentUp.Server.Features.ExternalAccess.Services;
using AgentUp.Server.Features.Git.Controllers;
using AgentUp.Server.Features.Git.Services;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Features.Workspaces.Services;

namespace AgentUp.Server.Tests.Fake;

/// <summary>
/// The External access slice over in-memory team members, a fake Git HEAD, a fixed resolver,
/// and a proxy factory that records the authorizer instead of opening a socket.
/// </summary>
internal sealed class ExternalAccessHarness
{
    private readonly WorkspaceQueryController _workspaces;

    public ExternalAccessHarness(WorkspaceRegistry registry, FixedHostResolver resolver, TimeProvider? clock = null)
    {
        var workspaces = _workspaces = new WorkspaceQueryController(registry);
        Resolver = resolver;
        Service = new ExternalAccessService(
            new TeamMemberController(new TeamMemberService(Settings, workspaces)),
            new GitQueryController(new GitChangeTreeService(workspaces, Git, new FakeWorkspacePromptGuard())),
            workspaces,
            Proxies,
            resolver,
            ServerAddresses,
            clock);
        Controller = new ExternalAccessController(Service);
    }

    public InMemoryAgentWorkspaceSettingsRepository Settings { get; } = new();

    public FakeGitWorkingTreeProvider Git { get; } = new();

    public RecordingEgressProxyFactory Proxies { get; } = new();

    public FixedServerAddresses ServerAddresses { get; } = new();

    public FixedHostResolver Resolver { get; }

    public ExternalAccessService Service { get; }

    public ExternalAccessController Controller { get; }

    public int AllocatedHttpPort(string workspaceId) =>
        _workspaces.GetById(workspaceId)!.Applications.SelectMany(application => application.AllocatedPorts).First().AllocatedPort;

    public void Make(string workspaceId, TeamMemberKind kind) =>
        Settings.Save(Settings.Get(workspaceId) with { Member = kind });

    /// <summary>Commits an <c>agent-up.json</c> whose epic manager may reach <paramref name="domains"/>.</summary>
    public void Commit(params string[] domains) =>
        Git.HeadFiles[ExternalDomainAllowlist.FileName] =
            $$$"""{"name":"Harbor","epicManager":{"allowedDomains":[{{{string.Join(",", domains.Select(domain => $"\"{domain}\""))}}}]}}""";
}

internal sealed class FixedHostResolver : IExternalHostResolver
{
    public Dictionary<string, IPAddress[]> Answers { get; } = new(StringComparer.Ordinal);

    public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IPAddress>>(Answers.GetValueOrDefault(host) ?? []);
}

internal sealed class FixedServerAddresses : IServerAddressProvider
{
    public HashSet<IPAddress> Held { get; } = [];

    public bool IsServerAddress(IPAddress address) => Held.Contains(address);
}

internal sealed class RecordingEgressProxyFactory : IEgressProxyFactory
{
    public List<Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>>> Started { get; } = [];

    public IEgressProxy Start(Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> authorize)
    {
        Started.Add(authorize);
        return new AddressOnlyProxy($"http://127.0.0.1:{40000 + Started.Count}", this);
    }

    public List<string> Disposed { get; } = [];

    private sealed class AddressOnlyProxy(string address, RecordingEgressProxyFactory factory) : IEgressProxy
    {
        public string Address { get; } = address;

        public ValueTask DisposeAsync()
        {
            factory.Disposed.Add(Address);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A clock the test moves by hand.</summary>
internal sealed class SteppedClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan by) => _now += by;

    public override DateTimeOffset GetUtcNow() => _now;
}
