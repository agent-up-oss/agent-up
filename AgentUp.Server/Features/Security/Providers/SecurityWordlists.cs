namespace AgentUp.Server.Features.Security.Providers;

/// <summary>
/// Kali wordlists for the workspace tools, always materialized into the Server's own scratch
/// directory so the sandbox binds exactly one predictable directory. A SecLists install
/// (the <c>seclists</c> package, or <c>AGENTUP_SECLISTS_ROOT</c>) supplies the real lists;
/// without it the built-in fallback keeps a scan meaningful instead of failing the tool.
/// </summary>
public sealed class SecurityWordlists(string scratchRoot)
{
    public const string DirectoryList = "paths";
    public const string PasswordList = "passwords";
    public const string UserList = "usernames";

    private static readonly IReadOnlyDictionary<string, string[]> SecListsCandidates =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [DirectoryList] = ["Discovery/Web-Content/common.txt"],
            [PasswordList] = ["Passwords/common.txt"],
            [UserList] = ["Usernames/top-usernames-shortlist.txt"]
        };

    private static readonly IReadOnlyDictionary<string, string> Fallbacks =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DirectoryList] = string.Join('\n',
                "index", "login", "admin", "api", "api/health", "dashboard", "debug", "graphql",
                "health", "metrics", "status", "swagger", "actuator", "static", "assets", "uploads",
                "config", "backup", "env", ".env", "wp-login.php", "phpmyadmin", "console", "manager") + "\n",
            [PasswordList] = string.Join('\n',
                "password", "123456", "admin", "letmein", "welcome", "password1", "qwerty",
                "123456789", "secret", "changeme", "test", "passw0rd", "root", "toor") + "\n",
            [UserList] = string.Join('\n',
                "admin", "root", "test", "user", "guest", "operator", "demo") + "\n"
        };

    public string PathFor(string workspaceId, string kind) =>
        Path.Join(DirectoryPath(workspaceId), kind + ".txt");

    private string DirectoryPath(string workspaceId) =>
        Path.Join(scratchRoot, Sanitize(workspaceId), "wordlists");

    /// <summary>The scratch wordlist directory a sandbox run must bind read-only.</summary>
    public string DirectoryFor(string workspaceId) => DirectoryPath(workspaceId);

    public async Task<string> EnsureAsync(string workspaceId, string kind, CancellationToken cancellationToken)
    {
        if (!Fallbacks.TryGetValue(kind, out var fallback))
            throw new ArgumentException($"Unknown wordlist kind '{kind}'.", nameof(kind));
        var path = PathFor(workspaceId, kind);
        if (File.Exists(path))
            return path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var source = SecListsCandidates.TryGetValue(kind, out var candidates)
            ? FindInSecLists(candidates)
            : null;
        var content = source is not null ? await File.ReadAllTextAsync(source, cancellationToken) : fallback;
        // Publish atomically: the final path appears only once the whole list is on disk, so a
        // concurrent caller never binds a sandbox to a half-written wordlist.
        var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllTextAsync(staging, content, cancellationToken);
        File.Move(staging, path, overwrite: true);
        return path;
    }

    private static string? FindInSecLists(string[] relativePaths)
    {
        var roots = new List<string?>
        {
            Environment.GetEnvironmentVariable("AGENTUP_SECLISTS_ROOT"),
            "/usr/share/seclists",
            "/usr/local/share/seclists"
        };
        return roots
            .Where(root => !string.IsNullOrWhiteSpace(root))
            .SelectMany(root => relativePaths.Select(relative => Path.Join(root!, relative)))
            .FirstOrDefault(File.Exists);
    }

    private static string Sanitize(string workspaceId)
    {
        var safe = new string(workspaceId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return safe.Length == 0 ? "workspace" : safe;
    }
}
