using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.ExternalAccess.E2E;

/// <summary>
/// A repository whose committed <c>agent-up.json</c> lets an epic manager reach the staged
/// frontend and API, and declares one web application on loopback plus one hosted desktop
/// application. The desktop application is a small checker that calls the same external
/// domains through whatever proxy its environment names and writes what it saw to a file.
/// </summary>
internal sealed class ExternalAccessWorkspace : IDisposable
{
    private const string Web = """
        import http.server, os
        PAGE = b'<!doctype html><title>Harbor</title><h1>Harbor local</h1>'
        class Page(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                self.send_response(200)
                self.send_header('content-type', 'text/html')
                self.end_headers()
                self.wfile.write(PAGE)
            def log_message(self, *args):
                pass
        http.server.HTTPServer(('127.0.0.1', int(os.environ['WEB_PORT'])), Page).serve_forever()
        """;

    // urllib reads http_proxy from the environment, as most HTTP clients a desktop application
    // uses do. The result is written once, then the process stays up like a real window would.
    private const string Checker = """
        import json, sys, time, urllib.request
        def probe(url):
            try:
                with urllib.request.urlopen(url, timeout=15) as response:
                    return response.read().decode()
            except Exception as error:
                return 'blocked: ' + str(error)
        result = {
            'proxy': __import__('os').environ.get('http_proxy', ''),
            'api': probe('http://API/status'),
            'admin': probe('http://ADMIN/'),
        }
        with open(sys.argv[1], 'w') as output:
            json.dump(result, output)
        while True:
            time.sleep(60)
        """;

    private const string Configuration = """
        {
          "name": "Harbor",
          "epicManager": { "allowedDomains": [ "STAGING", "API" ] },
          "applications": [
            {
              "name": "Web",
              "command": "python3 WEBAPP",
              "ports": [ { "variable": "WEB_PORT", "defaultPort": 5900, "protocol": "http" } ]
            }
          ],
          "desktopApplications": [
            {
              "name": "Checker",
              "command": "python3 CHECKER RESULT",
              "path": ".",
              "runtime": "linux",
              "window": { "width": 640, "height": 480 }
            }
          ]
        }
        """;

    private ExternalAccessWorkspace(string path, string scripts)
    {
        Path = path;
        Scripts = scripts;
    }

    public string Path { get; }

    private string Scripts { get; }

    /// <summary>Where the desktop checker writes what it could reach.</summary>
    public string CheckerResult => System.IO.Path.Join(Scripts, "checker-result.json");

    public static async Task<ExternalAccessWorkspace> CreateAsync()
    {
        var path = Directory.CreateTempSubdirectory("agent-up-external-access").FullName;
        var scripts = Directory.CreateTempSubdirectory("agent-up-external-access-scripts").FullName;
        var webApp = System.IO.Path.Join(scripts, "web.py");
        var checker = System.IO.Path.Join(scripts, "checker.py");
        await File.WriteAllTextAsync(webApp, Web);
        await File.WriteAllTextAsync(checker, Checker
            .Replace("API", ServerDomain.StagingApiDomain, StringComparison.Ordinal)
            .Replace("ADMIN", ServerDomain.UnlistedDomain, StringComparison.Ordinal));
        var workspace = new ExternalAccessWorkspace(path, scripts);
        await File.WriteAllTextAsync(System.IO.Path.Join(path, "agent-up.json"), Configuration
            .Replace("STAGING", ServerDomain.StagingDomain, StringComparison.Ordinal)
            .Replace("\"API\"", $"\"{ServerDomain.StagingApiDomain}\"", StringComparison.Ordinal)
            .Replace("WEBAPP", webApp, StringComparison.Ordinal)
            .Replace("CHECKER", checker, StringComparison.Ordinal)
            .Replace("RESULT", workspace.CheckerResult, StringComparison.Ordinal));
        await TestGitRepository.InitializeAsync(path);
        await TestGitRepository.CommitAllAsync(path, "Harbor on staging");
        return workspace;
    }

    /// <summary>Adds the unlisted domain in the working tree only, the way an uncommitted edit would.</summary>
    public Task ListUnlistedDomainWithoutCommittingAsync()
    {
        var file = System.IO.Path.Join(Path, "agent-up.json");
        var text = File.ReadAllText(file).Replace(
            $"\"{ServerDomain.StagingApiDomain}\" ]",
            $"\"{ServerDomain.StagingApiDomain}\", \"{ServerDomain.UnlistedDomain}\" ]",
            StringComparison.Ordinal);
        return File.WriteAllTextAsync(file, text);
    }

    public void Dispose()
    {
        foreach (var directory in new[] { Path, Scripts })
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                TestContext.Out.WriteLine($"Could not remove {directory}: {exception.Message}");
            }
        }
    }
}
