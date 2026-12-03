using System.Net;
using System.Text;
using AgentUp.Server.Features.Ports.Controllers;
using AgentUp.Server.Features.Security.Models;
using AgentUp.Server.Features.Security.Providers;
using AgentUp.Server.Features.Security.Services;
using AgentUp.Server.Tests.Fake;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentUp.Server.Tests.Features.Security.E2E;

/// <summary>
/// Proves the Security slice against a live vulnerable web application on a real loopback
/// listener: the open port really appears in the scan, the fake Apache banner really matches
/// the fingerprint, a hidden path really falls out of the directory brute-force, sqlmap really
/// injects the query parameter, and hydra really breaks the weak login. The tools run through
/// the same sandbox the Server uses, so this exercises the whole path — target validation,
/// wordlist materialization, argument building, and bubblewrap confinement — not just the
/// argument builders. Runs on Linux hosts through the Server's Nix shell, where bubblewrap
/// and the Kali tools are on PATH.
/// </summary>
[TestFixture]
[Category("SecurityToolsE2E")]
[CancelAfter(540_000)]
[Timeout(540_000)]
internal sealed class SecurityToolsAttackE2ETests
{
    private string _root = "";

    [SetUp]
    public void SetUp() => _root = Path.Join(Path.GetTempPath(), "agentup-security-e2e-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException exception)
        {
            TestContext.Progress.WriteLine($"security e2e scratch cleanup failed: {exception.Message}");
        }
    }

    [Test]
    public async Task PortScan_names_the_open_port_of_the_running_application()
    {
        using var app = VulnerableApp.Start();
        var result = await RunAsync("security_port_scan", app.TargetUrl("/"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True, result.Error);
            Assert.That(result.Output, Does.Contain($"{app.Port}/tcp").And.Contain("open"));
        });
    }

    [Test]
    public async Task Fingerprint_recognizes_the_server_banner_the_application_broadcasts()
    {
        using var app = VulnerableApp.Start();
        var result = await RunAsync("security_fingerprint", app.TargetUrl("/"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True, result.Error);
            Assert.That(result.Output, Does.Contain("Apache"));
        });
    }

    [Test]
    public async Task DirectoryScan_finds_the_path_the_application_never_links()
    {
        using var app = VulnerableApp.Start();
        var result = await RunAsync("security_directory_scan", app.TargetUrl("/"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True, result.Error);
            Assert.That(result.Output, Does.Contain("/admin"));
        });
    }

    [Test]
    public async Task SqlInjection_proves_the_query_parameter_is_injectable()
    {
        using var app = VulnerableApp.Start();
        var result = await RunAsync("security_sql_inject", app.TargetUrl("/items?id=1"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True, result.Error);
            Assert.That(
                result.Output,
                Does.Contain("injectable").Or.Contain("vulnerable"),
                $"sqlmap did not report the parameter as injectable; output: {Tail(result.Output)}");
        });
    }

    [Test]
    public async Task CredentialBrute_breaks_the_weak_login_the_application_accepts()
    {
        using var app = VulnerableApp.Start();
        var result = await RunAsync(
            "security_credential_brute",
            app.TargetUrl("/login"),
            new SecurityRunOptions(FormPath: "/login", Username: "admin"));

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True, result.Error);
            Assert.That(result.Output, Does.Contain("admin").And.Contain("password"));
        });
    }

    private async Task<AgentUp.Server.Features.Security.DTOs.SecurityToolResultDto> RunAsync(
        string toolId,
        string targetUrl,
        SecurityRunOptions? options = null)
    {
        var service = new SecurityToolService(
            new WorkspaceTargetProvider(new PortsController(new InMemoryPortAllocationService())),
            new SecurityToolCatalog(),
            new SecurityWordlists(_root),
            new SecuritySandboxRunner(_root),
            NullLogger<SecurityToolService>.Instance);
        return await service.RunAsync("e2e", toolId, targetUrl, options ?? new SecurityRunOptions(), CancellationToken.None);
    }

    private static string Tail(string text) =>
        text.Length <= 400 ? text : "…" + text[^400..];

    /// <summary>
    /// A deliberately vulnerable web application on a free port inside the workspace range the
    /// in-memory allocator hands out (10000-10099): it broadcasts an Apache banner, hides an
    /// admin page, answers /items with a boolean- and error-distinguishable SQL echo, and
    /// accepts one weak login. Only the listener is fake; every attack goes through the real
    /// tools over TCP.
    /// </summary>
    private sealed class VulnerableApp : IDisposable
    {
        private const string TrueRow = """{"rows":[{"id":1,"name":"widget"}]}""";
        private const string FalseRows = """{"rows":[]}""";
        private const string SqlError = "sqlite3.OperationalError: near \"'\": syntax error";

        private readonly HttpListener _listener = new();

        private VulnerableApp(HttpListener listener, int port)
        {
            _listener = listener;
            Port = port;
        }

        public int Port { get; }

        public string TargetUrl(string path) => $"http://127.0.0.1:{Port}{path}";

        public static VulnerableApp Start()
        {
            for (var port = 10000; port <= 10099; port++)
            {
                var listener = new HttpListener();
                try
                {
                    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                    listener.Start();
                    var app = new VulnerableApp(listener, port);
                    _ = Task.Run(app.ServeAsync);
                    return app;
                }
                catch (HttpListenerException)
                {
                    listener.Close();
                }
            }

            throw new InvalidOperationException("no free loopback port in the workspace range 10000-10099 for the vulnerable application");
        }

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (HttpListenerException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                _ = Task.Run(() => HandleAsync(context));
            }
        }

        private static async Task HandleAsync(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;
            response.Headers["Server"] = "Apache/2.4.41 (Ubuntu)";
            try
            {
                var path = request.Url?.AbsolutePath ?? "/";
                if (request.HttpMethod == "POST" && path == "/login")
                {
                    await HandleLoginAsync(request, response);
                    return;
                }

                switch (path)
                {
                    case "/":
                        Write(context, 200, "<html><body><h1>Demo shop</h1><!-- agent-up vulnerable demo --></body></html>");
                        break;
                    case "/admin":
                        Write(context, 200, "<html><body>Admin console</body></html>");
                        break;
                    case "/items":
                        var id = request.QueryString["id"];
                        if (id is { Length: > 0 } && id.Contains('\'') && !id.Contains("''") && !id.Contains("--") && !id.Contains("#"))
                            Write(context, 500, SqlError);
                        else
                            Write(context, 200, RespondsTrue(id) ? TrueRow : FalseRows);
                        break;
                    case "/login":
                        Write(context, 200, "<html><body><form method=\"post\"><input name=\"username\"><input name=\"password\" type=\"password\"></form></body></html>");
                        break;
                    default:
                        Write(context, 404, "not found");
                        break;
                }
            }
            catch (IOException)
            {
                context.Response.Abort();
            }
        }

        private static async Task HandleLoginAsync(HttpListenerRequest request, HttpListenerResponse response)
        {
            using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
            var body = await reader.ReadToEndAsync();
            var fields = body.Split('&')
                .Select(pair => pair.Split('=', 2))
                .Where(parts => parts.Length == 2)
                .ToDictionary(parts => Uri.UnescapeDataString(parts[0]), parts => Uri.UnescapeDataString(parts[1]), StringComparer.Ordinal);
            var ok = fields.GetValueOrDefault("username") == "admin" && fields.GetValueOrDefault("password") == "password";
            // Both outcomes answer 200: hydra treats any HTTP error status as an auth failure
            // of its own module, so a real weak-credential form must be judged by its text,
            // exactly as the catalog's F= marker does.
            var (status, text) = ok
                ? (200, "<html><body>Welcome back, admin. You are signed in.</body></html>")
                : (200, "<html><body>Invalid username or password.</body></html>");
            response.StatusCode = status;
            var bytes = Encoding.UTF8.GetBytes(text);
            await response.OutputStream.WriteAsync(bytes);
            response.Close();
        }

        /// <summary>
        /// Answers an injected id value so a boolean-based probe can tell truth from falsehood
        /// and an unescaped quote surfaces a SQL error, mirroring what a real vulnerable query
        /// would do.
        /// </summary>
        private static bool RespondsTrue(string? id)
        {
            if (string.IsNullOrEmpty(id))
                return true;
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(id, @"(\d+)\s*=\s*(\d+)"))
            {
                if (match.Groups[1].Value != match.Groups[2].Value)
                    return false;
            }

            return true;
        }

        private static void Write(HttpListenerContext context, int status, string body)
        {
            context.Response.StatusCode = status;
            var bytes = Encoding.UTF8.GetBytes(body);
            context.Response.OutputStream.Write(bytes);
            context.Response.Close();
        }

        public void Dispose() => _listener.Close();
    }
}
