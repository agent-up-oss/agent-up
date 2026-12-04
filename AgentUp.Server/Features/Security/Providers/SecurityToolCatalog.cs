using AgentUp.Server.Features.Ports.Models;
using AgentUp.Server.Features.Security.Models;

namespace AgentUp.Server.Features.Security.Providers;

/// <summary>
/// The closed set of Kali-backed security tools and how each is argued. The command names here
/// are the only executables a security MCP call can ever start; anything else — a caller-supplied
/// path, a shell, an unlisted binary — is refused before a process is created.
/// </summary>
public sealed class SecurityToolCatalog
{
    public static readonly IReadOnlySet<string> Commands =
        new HashSet<string>(StringComparer.Ordinal) { "nmap", "whatweb", "gobuster", "nikto", "sqlmap", "hydra" };

    private static readonly IReadOnlyDictionary<string, SecurityToolSpec> Specs =
        new Dictionary<string, SecurityToolSpec>(StringComparer.Ordinal)
        {
            ["security_port_scan"] = new(
                "security_port_scan", "nmap",
                "TCP-connect scan of the workspace's allocated port range; names every port the running revision listens on.",
                TimeSpan.FromSeconds(90)),
            ["security_fingerprint"] = new(
                "security_fingerprint", "whatweb",
                "Fingerprints the web application: server, frameworks, JavaScript libraries, and security headers a revision exposes.",
                TimeSpan.FromSeconds(60)),
            ["security_directory_scan"] = new(
                "security_directory_scan", "gobuster",
                "Brute-forces hidden paths and files against the target with a wordlist, mapping surfaces the interface never links.",
                TimeSpan.FromSeconds(150), SecurityWordlists.DirectoryList),
            ["security_vulnerability_scan"] = new(
                "security_vulnerability_scan", "nikto",
                "Scans the web server for known weaknesses, outdated components, and risky default files.",
                TimeSpan.FromSeconds(150)),
            ["security_sql_inject"] = new(
                "security_sql_inject", "sqlmap",
                "Probes the target's query parameters for SQL injection and, when one is found, extracts the database to prove real data access.",
                TimeSpan.FromSeconds(240)),
            ["security_credential_brute"] = new(
                "security_credential_brute", "hydra",
                "Brute-forces a login form with a username and password wordlist to prove weak credentials are actually breakable.",
                TimeSpan.FromSeconds(180), SecurityWordlists.PasswordList)
        };

    public static SecurityToolSpec? Find(string toolId) =>
        Specs.GetValueOrDefault(toolId);

    public static IReadOnlyCollection<SecurityToolSpec> All => Specs.Values.ToArray();

    /// <summary>Builds the process arguments for one call against an already-validated target.</summary>
    public SecurityToolInvocation Build(
        string toolId,
        SecurityTarget target,
        WorkspacePortRange range,
        SecurityRunOptions options,
        IReadOnlyDictionary<string, string> wordlists)
    {
        var spec = Find(toolId) ?? throw new ArgumentException($"Unknown security tool '{toolId}'.", nameof(toolId));
        var arguments = toolId switch
        {
            "security_port_scan" => BuildNmap(target, range),
            "security_fingerprint" => [$"--color=never", "--no-errors", "--follow-redirect=never", "-a", "1", target.BaseUrl + target.Path],
            "security_directory_scan" => BuildGobuster(target, options, wordlists),
            "security_vulnerability_scan" => ["-h", target.BaseUrl + target.Path, "-Cok", "-maxtime", "2m"],
            "security_sql_inject" => BuildSqlmap(target, options),
            "security_credential_brute" => BuildHydra(target, options, wordlists),
            _ => throw new ArgumentException($"Unknown security tool '{toolId}'.", nameof(toolId))
        };
        var timeout = toolId == "security_sql_inject" && options.Deep ? TimeSpan.FromSeconds(420) : spec.Timeout;
        return new SecurityToolInvocation(spec.Id, spec.Command, arguments, timeout, target.BaseUrl + target.Path);
    }

    private static IReadOnlyList<string> BuildNmap(SecurityTarget target, WorkspacePortRange range)
    {
        // An IPv6 literal arrives bracketed from the URL parser; nmap wants the bare address
        // plus -6, otherwise it parses the brackets as part of an IPv4 operand and scans nothing.
        var host = target.Host;
        var ipv6 = host.Contains(':');
        if (ipv6)
            host = host.Trim('[', ']');
        var arguments = new List<string>
        {
            "-Pn", "-n", "-sT", "--open", "-T4",
            $"-p{range.BasePort}-{range.EndPort}"
        };
        if (ipv6)
            arguments.Add("-6");
        arguments.Add(host);
        return arguments;
    }

    private static IReadOnlyList<string> BuildGobuster(SecurityTarget target, SecurityRunOptions options, IReadOnlyDictionary<string, string> wordlists)
    {
        var arguments = new List<string>
        {
            "dir", "-u", target.BaseUrl + "/", "-w", Require(wordlists, SecurityWordlists.DirectoryList),
            "-q", "-t", "10", "--timeout", "4s", "-k", "-e"
        };
        if (!string.IsNullOrWhiteSpace(options.Extensions))
        {
            arguments.Add("-x");
            arguments.Add(options.Extensions!);
        }

        return arguments;
    }

    // sqlmap's HTTP client follows 3xx redirects unconditionally and exposes no CLI option to
    // stop; gobuster and nikto do not follow them, and whatweb is pinned to
    // --follow-redirect=never above. The runner therefore routes sqlmap through a
    // SecurityRedirectGuard: an absolute request for any authority other than the validated
    // target is refused before a socket opens, so a redirect cannot carry the tool to another
    // workspace's port.
    private static IReadOnlyList<string> BuildSqlmap(SecurityTarget target, SecurityRunOptions options)
    {
        var arguments = new List<string>
        {
            "-u", target.BaseUrl + target.Path,
            "--batch", "--flush-session", "--level=2", "--risk=1", "--threads=2", "--current-db"
        };
        if (options.Deep)
        {
            arguments.Add("--tables");
            arguments.Add("--dump");
            arguments.Add("--stop=5");
        }

        return arguments;
    }

    private static IReadOnlyList<string> BuildHydra(SecurityTarget target, SecurityRunOptions options, IReadOnlyDictionary<string, string> wordlists)
    {
        var formPath = string.IsNullOrWhiteSpace(options.FormPath) ? target.Path : options.FormPath!;
        if (!formPath.StartsWith('/'))
            formPath = "/" + formPath;
        var userField = string.IsNullOrWhiteSpace(options.UserField) ? "username" : options.UserField!;
        var passField = string.IsNullOrWhiteSpace(options.PassField) ? "password" : options.PassField!;
        var failure = string.IsNullOrWhiteSpace(options.FailureText) ? "Invalid" : options.FailureText!;
        var users = string.IsNullOrWhiteSpace(options.Username)
            ? new[] { "-L", Require(wordlists, SecurityWordlists.UserList) }
            : new[] { "-l", options.Username! };
        return
        [
            "-s", target.Port.ToString(), "-t", "8", "-f",
            .. users, "-P", Require(wordlists, SecurityWordlists.PasswordList),
            target.Host,
            target.Scheme == Uri.UriSchemeHttps ? "https-post-form" : "http-post-form",
            $"{EscapeFormComponent(formPath)}:{EscapeFormComponent(userField)}=^USER^&{EscapeFormComponent(passField)}=^PASS^:F={EscapeFormComponent(failure)}"
        ];
    }

    // hydra splits the http-post-form spec on unescaped colons, so a failure string like
    // "Error: Invalid" would otherwise be cut at the colon and the module would reject the rest.
    // Only ':' and the escape character itself are rewritten; '=' is plain data inside a field.
    private static string EscapeFormComponent(string value) =>
        value.Replace("\\", "\\\\").Replace(":", "\\:");

    private static string Require(IReadOnlyDictionary<string, string> wordlists, string kind) =>
        wordlists.TryGetValue(kind, out var path)
            ? path
            : throw new InvalidOperationException($"security tool needs the '{kind}' wordlist.");
}
