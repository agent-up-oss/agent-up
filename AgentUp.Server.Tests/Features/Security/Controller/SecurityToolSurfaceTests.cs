using AgentUp.Server.Tests.Support;
using AgentUp.Server.Features.Ports.Controllers;
using AgentUp.Server.Features.Security.Controllers;
using AgentUp.Server.Features.Security.Interfaces;
using AgentUp.Server.Features.Security.Models;
using AgentUp.Server.Features.Security.Providers;
using AgentUp.Server.Features.Security.Services;
using AgentUp.Server.Tests.Fake;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentUp.Server.Tests.Features.Security.Controller;

[TestFixture]
public sealed class SecurityToolSurfaceTests : IDisposable
{
    private readonly string _root = Path.Join(Path.GetTempPath(), "agentup-security-surface-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException ex)
        {
            TestContext.Progress.WriteLine($"security surface test root left behind: {ex.Message}");
        }
    }

    [Test]
    public async Task EveryTool_reaches_the_runner_with_its_allowlisted_command()
    {
        var runner = new RecordingRunner();
        var tools = Tools(runner);

        await tools.PortScan("main", "http://127.0.0.1:10001/", default);
        await tools.Fingerprint("main", "http://127.0.0.1:10001/", default);
        await tools.DirectoryScan("main", "http://127.0.0.1:10001/", null, default);
        await tools.VulnerabilityScan("main", "http://127.0.0.1:10001/", default);
        await tools.SqlInject("main", "http://127.0.0.1:10001/items?id=1", false, default);
        await tools.CredentialBrute("main", "http://127.0.0.1:10001/", null, null, null, null, null, default);

        Assert.That(runner.Commands, Is.EqualTo(new[] { "nmap", "whatweb", "gobuster", "nikto", "sqlmap", "hydra" }));
    }

    [Test]
    public async Task Deep_sql_inject_is_the_only_call_that_asks_sqlmap_to_dump()
    {
        var runner = new RecordingRunner();
        var tools = Tools(runner);

        await tools.SqlInject("main", "http://127.0.0.1:10001/items?id=1", true, default);

        Assert.That(runner.Last!.Arguments, Does.Contain("--dump"));
    }

    [Test]
    public async Task An_unknown_tool_is_refused_with_the_list_of_what_exists()
    {
        var runner = new RecordingRunner();

        var unknown = await Service(runner)
            .RunAsync("main", "security_exploit", "http://127.0.0.1:10001/", new SecurityRunOptionsBuilder().Build(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(unknown.Ok, Is.False);
            Assert.That(unknown.Error, Does.Contain("security_sql_inject"));
            Assert.That(runner.Started, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task A_target_outside_the_workspace_range_never_starts_a_process()
    {
        var runner = new RecordingRunner();
        var tools = Tools(runner);

        var result = await tools.PortScan("main", "http://127.0.0.1:8080/", default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.False);
            Assert.That(result.Error, Does.Contain("10000-10099"));
            Assert.That(runner.Started, Is.EqualTo(0));
        });
    }

    private SecurityToolService Service(RecordingRunner runner) =>
        new(
            new WorkspaceTargetProvider(new PortsController(new InMemoryPortAllocationService())),
            new SecurityToolCatalog(),
            new SecurityWordlists(_root),
            runner,
            NullLogger<SecurityToolService>.Instance);

    private SecurityMcpTools Tools(RecordingRunner runner) => new(Service(runner));

    private sealed class RecordingRunner : ISecurityToolRunner
    {
        public List<string> Commands { get; } = [];
        public SecurityToolInvocation? Last { get; private set; }
        public int Started { get; private set; }

        public Task<SecurityToolOutcome> RunAsync(SecurityToolInvocation invocation, CancellationToken cancellationToken)
        {
            Commands.Add(invocation.Command);
            Last = invocation;
            Started++;
            return Task.FromResult(new SecurityToolOutcome(invocation.Tool, "http://127.0.0.1:10001/", true, 0, false, "ok", false, null));
        }
    }
}
