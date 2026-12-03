using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AgentUp.Server.Tests.Features.Agents.E2E;
using AgentUp.Server.Tests.Support;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AgentUp.Server.Tests.Features.ExternalAccess.E2E;

/// <summary>
/// An epic manager checking a deployed environment, with nothing faked: a published Server, the
/// real headless Chromium, a real hosted desktop application on Xvfb, and a real nginx edge
/// outside this host that routes three domains by name - the staged frontend, its API, and an
/// admin site no branch allowlists. The domains resolve through the host's own resolver, the
/// same way a Kubernetes ingress name would. <c>.github/scripts/run-external-access-e2e.sh</c>
/// starts nginx, points the names at it, and runs this category.
/// </summary>
[TestFixture]
[Category("ExternalAccessE2E")]
[NonParallelizable]
[Timeout(600_000)]
[CancelAfter(600_000)]
public sealed class ExternalAccessE2ETests
{
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(2);

    [Test]
    public async Task An_epic_managers_page_reaches_the_allowlisted_frontend_and_api_and_nothing_else()
    {
        await RequireResolvableAsync();
        await using var server = await StartServerAsync();
        using var workspace = await ExternalAccessWorkspace.CreateAsync();
        var workspaceId = await server.RegisterAsync(workspace.Path, "Epic manager");
        await SetMemberAsync(server, workspaceId, "EpicManager");
        await using var browser = await ConnectAsync(server, "browser");

        var opened = await CallAsync(browser, "browser_navigate", workspaceId, ("url", $"http://{ServerDomain.StagingDomain}/"));
        var api = await CallAsync(browser, "browser_wait_for_text", workspaceId, ("text", "api: healthy"), ("timeoutMs", 20_000));
        var admin = await CallAsync(browser, "browser_wait_for_text", workspaceId, ("text", "admin: blocked"), ("timeoutMs", 20_000));
        var direct = await CallAsync(browser, "browser_navigate", workspaceId, ("url", $"http://{ServerDomain.UnlistedDomain}/"));

        Assert.Multiple(() =>
        {
            Assert.That(opened.Succeeded, Is.True, opened.Message + server.Output);
            Assert.That(api.Succeeded, Is.True, "the page's own call to the allowlisted API went through: " + api.Message);
            Assert.That(admin.Succeeded, Is.True, "the page's call to a domain nginx serves but the branch does not list was refused: " + admin.Message);
            Assert.That(direct.Message, Does.Contain("epicManager.allowedDomains"), "the tool refuses an unlisted domain outright");
        });
    }

    [TestCase("Author")]
    [TestCase("DevReviewer")]
    [TestCase("PmReviewer")]
    public async Task Every_other_member_is_refused_the_domain_its_branch_lists(string kind)
    {
        await RequireResolvableAsync();
        await using var server = await StartServerAsync();
        using var workspace = await ExternalAccessWorkspace.CreateAsync();
        var workspaceId = await server.RegisterAsync(workspace.Path, kind);
        await SetMemberAsync(server, workspaceId, kind);
        await using var browser = await ConnectAsync(server, "browser");

        var opened = await CallAsync(browser, "browser_navigate", workspaceId, ("url", $"http://{ServerDomain.StagingDomain}/"));

        Assert.Multiple(() =>
        {
            Assert.That(opened.Succeeded, Is.False);
            Assert.That(opened.Message, Does.Contain("only this workspace's allocated local application ports"));
        });
    }

    [Test]
    public async Task An_allowlist_entry_that_is_not_committed_grants_nothing()
    {
        await RequireResolvableAsync();
        await using var server = await StartServerAsync();
        using var workspace = await ExternalAccessWorkspace.CreateAsync();
        await workspace.ListUnlistedDomainWithoutCommittingAsync();
        var workspaceId = await server.RegisterAsync(workspace.Path, "Epic manager");
        await SetMemberAsync(server, workspaceId, "EpicManager");
        await using var browser = await ConnectAsync(server, "browser");

        var opened = await CallAsync(browser, "browser_navigate", workspaceId, ("url", $"http://{ServerDomain.UnlistedDomain}/"));

        Assert.That(opened.Message, Does.Contain("epicManager.allowedDomains"), "the branch, not the working tree, decides");
    }

    [Test]
    public async Task An_epic_managers_own_app_and_desktop_app_sit_behind_the_same_fence()
    {
        await RequireResolvableAsync();
        await using var server = await StartServerAsync();
        using var workspace = await ExternalAccessWorkspace.CreateAsync();
        await using var orchestration = await ConnectAsync(server, "orchestration");
        var registered = await CallAsync(orchestration, "start_workspace", null, ("worktreePath", workspace.Path));
        var workspaceId = await WorkspaceIdAsync(server, workspace.Path, registered);
        await CallAsync(orchestration, "stop_workspace", workspaceId);
        File.Delete(workspace.CheckerResult);
        await SetMemberAsync(server, workspaceId, "EpicManager");
        await CallAsync(orchestration, "start_workspace", workspaceId);
        var port = await RunningWebPortAsync(server, workspaceId);
        await using var browser = await ConnectAsync(server, "browser");

        var local = await CallAsync(browser, "browser_navigate", workspaceId, ("url", $"http://127.0.0.1:{port}/"));
        var heading = await CallAsync(browser, "browser_wait_for_text", workspaceId, ("text", "Harbor local"), ("timeoutMs", 20_000));
        var checker = await CheckerResultAsync(workspace, server);

        Assert.Multiple(() =>
        {
            Assert.That(local.Succeeded && heading.Succeeded, Is.True, "its own app is reachable through the proxy: " + local.Message + heading.Message);
            Assert.That(checker["proxy"]?.GetValue<string>(), Does.StartWith("http://127.0.0.1:"), "the desktop app was given the egress proxy");
            Assert.That(checker["api"]?.GetValue<string>(), Does.Contain("healthy"), "the desktop app reached the allowlisted API");
            Assert.That(checker["admin"]?.GetValue<string>(), Does.StartWith("blocked").And.Contain("403"), "and was refused the unlisted domain");
        });
    }

    private static async Task RequireResolvableAsync()
    {
        string[] hosts = [ServerDomain.StagingDomain, ServerDomain.StagingApiDomain, ServerDomain.UnlistedDomain];
        var resolved = await Task.WhenAll(hosts.Select(ResolvesAsync));
        var missing = hosts.Where((_, index) => !resolved[index]).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException(
                $"{string.Join(", ", missing)} do not resolve on this host; run .github/scripts/run-external-access-e2e.sh, which starts the nginx edge and points the staging names at it.");
    }

    private static async Task<bool> ResolvesAsync(string host)
    {
        try
        {
            return (await Dns.GetHostAddressesAsync(host)).Length > 0;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }
    }

    private static Task<AgentUpServerProcess> StartServerAsync()
    {
        var environment = new Dictionary<string, string>();
        if (Environment.GetEnvironmentVariable("AGENTUP_EXTERNAL_ACCESS_E2E_CHROMIUM") is { Length: > 0 } chromium)
            environment["Browser__ExecutablePath"] = chromium;
        var serverAssembly = Path.Join(AppContext.BaseDirectory, "AgentUp.Server.dll");
        return AgentUpServerProcess.StartAsync(serverAssembly, environment, "Development");
    }

    private static async Task SetMemberAsync(AgentUpServerProcess server, string workspaceId, string kind)
    {
        using var response = await server.Http.PutAsJsonAsync($"api/workspaces/{workspaceId}/agent/member", new { kind });
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"Making the workspace a {kind} failed: {await response.Content.ReadAsStringAsync()}");
    }

    private static Task<McpClient> ConnectAsync(AgentUpServerProcess server, string endpoint) =>
        McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(server.Http.BaseAddress!, $"mcp/{endpoint}"),
            TransportMode = HttpTransportMode.StreamableHttp
        }));

    private static async Task<ToolOutcome> CallAsync(McpClient client, string tool, string? workspaceId, params (string Name, object Value)[] arguments)
    {
        var values = arguments.ToDictionary(argument => argument.Name, argument => (object?)argument.Value);
        if (workspaceId is not null)
            values["workspaceId"] = workspaceId;
        var result = await client.CallToolAsync(tool, values);
        var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        var parsed = TryParse(text);
        var succeeded = result.IsError != true && parsed?["succeeded"]?.GetValue<bool>() != false;
        return new ToolOutcome(succeeded, parsed?["message"]?.GetValue<string>() ?? text, text);
    }

    private static JsonNode? TryParse(string text)
    {
        try { return JsonNode.Parse(text); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static async Task<string> WorkspaceIdAsync(AgentUpServerProcess server, string path, ToolOutcome started)
    {
        var workspaces = await server.Http.GetFromJsonAsync<JsonArray>("api/workspaces") ?? [];
        return workspaces
            .Select(entry => entry!)
            .FirstOrDefault(entry => entry["worktreePath"]?.GetValue<string>() == path)?["id"]?.GetValue<string>()
            ?? throw new InvalidOperationException($"start_workspace did not register {path}: {started.Raw}{Environment.NewLine}{server.Output}");
    }

    private static async Task<int> RunningWebPortAsync(AgentUpServerProcess server, string workspaceId)
    {
        var deadline = DateTime.UtcNow + Budget;
        JsonNode? workspace = null;
        while (DateTime.UtcNow < deadline)
        {
            workspace = await server.Http.GetFromJsonAsync<JsonNode>($"api/workspaces/{workspaceId}");
            var port = workspace?["applications"]?.AsArray()
                .Where(application => application?["name"]?.GetValue<string>() == "Web")
                .SelectMany(application => application?["allocatedPorts"]?.AsArray() ?? [])
                .Select(entry => entry?["allocatedPort"]?.GetValue<int>())
                .FirstOrDefault(value => value is > 0);
            if (workspace?["state"]?.GetValue<string>() is "Running" or "Degraded" && port is { } allocated)
                return allocated;
            if (workspace?["state"]?.GetValue<string>() == "Failed")
                break;
            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new InvalidOperationException($"The workspace never ran: {workspace?.ToJsonString()}{Environment.NewLine}{server.Output}");
    }

    private static async Task<JsonNode> CheckerResultAsync(ExternalAccessWorkspace workspace, AgentUpServerProcess server)
    {
        var deadline = DateTime.UtcNow + Budget;
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(workspace.CheckerResult) && TryParse(await File.ReadAllTextAsync(workspace.CheckerResult)) is { } result)
                return result;
            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new InvalidOperationException($"The desktop checker never reported.{Environment.NewLine}{server.Output}");
    }

    private sealed record ToolOutcome(bool Succeeded, string Message, string Raw);
}
