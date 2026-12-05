using AgentUp.Server.Tests.Support;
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
                Does.Contain("Parameter: id").And.Contain("is vulnerable"),
                $"sqlmap did not confirm the 'id' parameter as vulnerable; output: {Tail(result.Output)}");
        });
    }

    [Test]
    public async Task CredentialBrute_breaks_the_weak_login_the_application_accepts()
    {
        using var app = VulnerableApp.Start();
        var result = await RunAsync(
            "security_credential_brute",
            app.TargetUrl("/login"),
            new SecurityRunOptionsBuilder().PostingTo("/login").AsUser("admin").Build());

        Assert.Multiple(() =>
        {
            Assert.That(result.Ok, Is.True, result.Error);
            // The fixture accepts only admin/password; hydra prints the winning pair as
            // "login: admin   password: password", so require the values, not the field labels.
            Assert.That(result.Output, Does.Contain("login: admin").And.Contain("password: password"));
        });
    }

    private async Task<AgentUp.Server.Features.Security.DTOs.SecurityToolResultDto> RunAsync(
        string toolId,
        string targetUrl,
        SecurityRunOptions? options = null)
    {
        _root = Path.Join(Path.GetTempPath(), "agentup-security-e2e-" + Guid.NewGuid().ToString("N"));
        var service = new SecurityToolService(
            new WorkspaceTargetProvider(new PortsController(new InMemoryPortAllocationService())),
            new SecurityToolCatalog(),
            new SecurityWordlists(_root),
            new SecuritySandboxRunner(_root),
            NullLogger<SecurityToolService>.Instance);
        return await service.RunAsync("e2e", toolId, targetUrl, options ?? new SecurityRunOptionsBuilder().Build(), CancellationToken.None);
    }

    private static string Tail(string text) =>
        text.Length <= 4000 ? text : "…" + text[^4000..];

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
                        try
                        {
                            var rows = new[] { 1, 2 }
                                .Where(rowId => new SqlQuery("(id=" + (id ?? "1") + ")", rowId).Matches)
                                .ToList();
                            Write(context, 200, rows.Count == 0
                                ? FalseRows
                                : "{\"rows\":[" + string.Join(",", rows.Select(rowId => $"{{\"id\":{rowId},\"name\":\"widget\"}}")) + "]}");
                        }
                        catch (SqlSyntaxException)
                        {
                            Write(context, 500, SqlError);
                        }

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
        /// Evaluates the SQL fragment an injected id value produces inside "WHERE (id=value)" so
        /// a boolean probe can tell truth from falsehood, the rendered content changes with the
        /// id, and anything that is not valid SQL - an unescaped quote, or sqlmap's deliberate
        /// "%d %d" invalid-statement probe - surfaces a 500 exactly as a real query would.
        /// </summary>
        private sealed class SqlQuery
        {
            private enum TokenKind { Number, Name, Operator, Open, Close }

            private readonly List<(TokenKind Kind, string Text, long Value)> _tokens;
            private int _index;

            public SqlQuery(string expression, long rowId)
            {
                _rowId = rowId;
                _tokens = Tokenize(expression);
            }

            private readonly long _rowId;

            public bool Matches
            {
                get
                {
                    var result = ParseOr();
                    if (_index != _tokens.Count)
                    {
                        throw new SqlSyntaxException("unconsumed input");
                    }

                    return result != 0;
                }
            }

            private static List<(TokenKind Kind, string Text, long Value)> Tokenize(string input)
            {
                string[] operators = ["<=", ">=", "<>", "!=", "=", "<", ">"];
                var tokens = new List<(TokenKind Kind, string Text, long Value)>();
                var position = 0;
                while (position < input.Length)
                {
                    var current = input[position];
                    if (char.IsWhiteSpace(current))
                    {
                        position++;
                    }
                    else if (current == '#' || (current == '-' && position + 1 < input.Length && input[position + 1] == '-'))
                    {
                        break;
                    }
                    else if (char.IsAsciiDigit(current))
                    {
                        var start = position;
                        while (position < input.Length && char.IsAsciiDigit(input[position]))
                        {
                            position++;
                        }

                        tokens.Add((TokenKind.Number, input[start..position], long.Parse(input[start..position])));
                    }
                    else if (char.IsAsciiLetter(current) || current == '_')
                    {
                        var start = position;
                        while (position < input.Length && (char.IsAsciiLetterOrDigit(input[position]) || input[position] == '_'))
                        {
                            position++;
                        }

                        tokens.Add((TokenKind.Name, input[start..position], 0));
                    }
                    else if (current == '(')
                    {
                        position++;
                        tokens.Add((TokenKind.Open, "(", 0));
                    }
                    else if (current == ')')
                    {
                        position++;
                        tokens.Add((TokenKind.Close, ")", 0));
                    }
                    else
                    {
                        var op = operators.FirstOrDefault(candidate =>
                            input.AsSpan(position).StartsWith(candidate, StringComparison.Ordinal));
                        if (op is null)
                        {
                            throw new SqlSyntaxException($"unexpected character '{current}'");
                        }

                        position += op.Length;
                        tokens.Add((TokenKind.Operator, op, 0));
                    }
                }

                return tokens;
            }

            private long ParseOr()
            {
                var value = ParseAnd();
                while (IsKeyword("OR"))
                {
                    _index++;
                    value = ParseAnd() != 0 || value != 0 ? 1 : 0;
                }

                return value;
            }

            private long ParseAnd()
            {
                var value = ParseNot();
                while (IsKeyword("AND"))
                {
                    _index++;
                    value = ParseNot() != 0 && value != 0 ? 1 : 0;
                }

                return value;
            }

            private long ParseNot()
            {
                if (!IsKeyword("NOT"))
                {
                    return ParseComparison();
                }

                _index++;
                return ParseNot() == 0 ? 1 : 0;
            }

            private long ParseComparison()
            {
                var left = ParsePrimary();
                if (_index >= _tokens.Count || _tokens[_index].Kind != TokenKind.Operator)
                {
                    return left;
                }

                var op = _tokens[_index++].Text;
                var right = ParsePrimary();
                return op switch
                {
                    "=" => left == right ? 1 : 0,
                    "!=" or "<>" => left != right ? 1 : 0,
                    "<" => left < right ? 1 : 0,
                    ">" => left > right ? 1 : 0,
                    "<=" => left <= right ? 1 : 0,
                    _ => left >= right ? 1 : 0,
                };
            }

            private long ParsePrimary()
            {
                if (_index >= _tokens.Count)
                {
                    throw new SqlSyntaxException("unexpected end of expression");
                }

                var token = _tokens[_index];
                switch (token.Kind)
                {
                    case TokenKind.Open:
                        _index++;
                        var inner = ParseOr();
                        if (_index >= _tokens.Count || _tokens[_index].Kind != TokenKind.Close)
                        {
                            throw new SqlSyntaxException("expected a closing parenthesis");
                        }

                        _index++;
                        return inner;
                    case TokenKind.Number:
                        _index++;
                        return token.Value;
                    case TokenKind.Name when token.Text.Equals("id", StringComparison.OrdinalIgnoreCase):
                        _index++;
                        return _rowId;
                    default:
                        throw new SqlSyntaxException($"unexpected token '{token.Text}'");
                }
            }

            private bool IsKeyword(string keyword) =>
                _index < _tokens.Count && _tokens[_index].Kind == TokenKind.Name &&
                _tokens[_index].Text.Equals(keyword, StringComparison.OrdinalIgnoreCase);
        }

        private sealed class SqlSyntaxException : Exception
        {
            public SqlSyntaxException(string message)
                : base(message)
            {
            }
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
