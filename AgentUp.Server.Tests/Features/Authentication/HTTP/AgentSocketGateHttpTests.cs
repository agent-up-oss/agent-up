using System.Net;
using System.Net.Sockets;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Agents.Providers;
using AgentUp.Server.Features.Agents.Services;
using AgentUp.Server.Features.Authentication.Interfaces;
using AgentUp.Server.Features.Authentication.Providers;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace AgentUp.Server.Tests.Features.Authentication.HTTP;

/// <summary>Real Kestrel on a TCP port and a Unix socket at once, as the Server listens.</summary>
[TestFixture]
public sealed class AgentSocketGateHttpTests
{
    [TestCase("/api/workspaces")]
    [TestCase("/api/workspaces/author-1/agent/permissions")]
    [TestCase("/swagger/index.html")]
    [TestCase("/")]
    [TestCase("/api/agent-model/../workspaces")]
    [TestCase("/api/agent-modeling")]
    [TestCase("/mcp/orchestration")]
    public async Task A_sandboxed_agent_is_refused_everything_that_is_not_its_own(string path)
    {
        await using var host = await Host.StartAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(await host.OverSocketAsync(path), Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await host.OverTcpAsync(path), Is.EqualTo(HttpStatusCode.OK), "a person's client on the same Server is unaffected");
        });
    }

    [Test]
    public async Task A_sandboxed_agent_reaches_its_model_and_mcp_with_a_live_credential_only()
    {
        await using var host = await Host.StartAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(await host.OverSocketAsync("/api/agent-model/key/opencode/v1/models"), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await host.OverSocketAsync("/mcp/tasks", host.Credential), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await host.OverSocketAsync("/mcp/tasks", "forged"), Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await host.OverSocketAsync("/api/workspaces", host.Credential), Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly DirectoryInfo _data;
        private readonly HttpClient _tcp;
        private readonly HttpClient _socket;

        private Host(WebApplication app, DirectoryInfo data, string socketPath, string credential)
        {
            _app = app;
            _data = data;
            Credential = credential;
            _tcp = new HttpClient { BaseAddress = new Uri(app.Urls.First(url => !url.Contains("unix:", StringComparison.Ordinal))) };
            _socket = new HttpClient(new SocketsHttpHandler
            {
                ConnectCallback = async (_, cancellationToken) =>
                {
                    var connection = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    await connection.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellationToken);
                    return new NetworkStream(connection, ownsSocket: true);
                }
            })
            { BaseAddress = new Uri("http://127.0.0.1") };
        }

        public string Credential { get; }

        public static async Task<Host> StartAsync()
        {
            var data = Directory.CreateTempSubdirectory("agent-gate-");
            var socketPath = Path.Join(data.FullName, "a.sock");
            var sessions = new AgentMcpSessionService();
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0", $"http://unix:{socketPath}");
            builder.Services.AddSingleton<IAgentSocketGateMiddleware>(new AgentSocketGateMiddleware(Sessions(sessions)));
            var app = builder.Build();
            app.UseMiddleware<IAgentSocketGateMiddleware>();
            app.Run(context => context.Response.WriteAsync("reached"));
            await app.StartAsync();
            return new Host(app, data, socketPath, sessions.Issue("author-1"));
        }

        public async Task<HttpStatusCode> OverTcpAsync(string path) => (await _tcp.GetAsync(path)).StatusCode;

        public async Task<HttpStatusCode> OverSocketAsync(string path, string? credential = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (credential is not null)
                request.Headers.Add(AgentMcpServerProvider.SessionHeader, credential);
            using var response = await _socket.SendAsync(request);
            return response.StatusCode;
        }

        public async ValueTask DisposeAsync()
        {
            _tcp.Dispose();
            _socket.Dispose();
            await _app.DisposeAsync();
            _data.Delete(recursive: true);
        }
    }

    private static AgentMcpSessionController Sessions(AgentMcpSessionService sessions) =>
        new(sessions, new TeamMemberService(
            new InMemoryAgentWorkspaceSettingsRepository(),
            new WorkspaceQueryController(ServerTestComposition.CreateRegistry())));
}
