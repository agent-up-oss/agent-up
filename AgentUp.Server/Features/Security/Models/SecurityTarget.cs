using AgentUp.Server.Features.Ports.Models;

namespace AgentUp.Server.Features.Security.Models;

/// <summary>
/// A validated attack target: a loopback address the Server allocated to one workspace. A
/// security tool never receives a host the Server did not hand out, so a caller cannot point
/// nmap at a subnet or sqlmap at an internal service the workspace does not own.
/// </summary>
public sealed record SecurityTarget(string Scheme, string Host, int Port, string Path)
{
    public string BaseUrl => $"{Scheme}://{Host}:{Port}";

    /// <summary>
    /// Checks the target's shape — absolute http(s), loopback host — without consulting any
    /// port range, so an unparseable or non-loopback URL never causes a port allocation.
    /// </summary>
    public static bool TryParseShape(
        string? url,
        out string? scheme,
        out string? host,
        out int port,
        out string? path,
        out string? error)
    {
        scheme = null;
        host = null;
        port = 0;
        path = null;
        error = null;
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            error = "target must be an absolute http or https URL, such as http://127.0.0.1:10001/login.";
            return false;
        }

        if (!IsLoopback(uri.Host))
        {
            error = $"host '{uri.Host}' is not loopback; security tools attack only the workspace's own running applications.";
            return false;
        }

        scheme = uri.Scheme;
        host = uri.Host;
        port = uri.Port;
        path = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;
        return true;
    }

    /// <summary>
    /// Parses an absolute http(s) URL and requires the port to sit inside the workspace's
    /// allocated range. Loopback spellings only: the tools attack applications the Server is
    /// hosting, not hosts across the network.
    /// </summary>
    public static bool TryParse(
        string? url,
        WorkspacePortRange range,
        out SecurityTarget? target,
        out string? error)
    {
        target = null;
        if (!TryParseShape(url, out var scheme, out var host, out var port, out var path, out error))
            return false;

        if (!range.Contains(port))
        {
            error = $"port {port} is outside this workspace's allocated range {range.BasePort}-{range.EndPort}; use an address from the running application.";
            return false;
        }

        target = new SecurityTarget(scheme!, host!, port, path!);
        return true;
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals("localhost.localdomain", StringComparison.OrdinalIgnoreCase)
        || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
        || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase)
        || System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address);
}
