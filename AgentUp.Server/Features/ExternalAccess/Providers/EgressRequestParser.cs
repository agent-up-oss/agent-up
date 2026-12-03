using System.Text;
using AgentUp.Server.Features.ExternalAccess.Models;

namespace AgentUp.Server.Features.ExternalAccess.Providers;

/// <summary>
/// Reads the head of a forward-proxy request: <c>CONNECT host:port</c> for a tunnel, or an
/// absolute-form <c>http://</c> request for plain HTTP, which is rewritten to origin form with
/// the proxy's hop-by-hop headers removed and <c>Connection: close</c>, so one client connection
/// can never be reused to reach a second host the check did not see. The client's <c>Host</c>
/// is replaced by the authority that was checked (RFC 9112 §3.2.2), so a shared edge that routes
/// by Host cannot be steered to a site the allowlist does not name.
/// </summary>
public static class EgressRequestParser
{
    private static readonly HashSet<string> HopByHop = new(StringComparer.OrdinalIgnoreCase)
    {
        "Proxy-Connection", "Proxy-Authorization", "Connection", "Keep-Alive"
    };

    /// <summary>The request, or why it cannot be forwarded.</summary>
    public static (EgressRequest? Request, string? Error) Parse(string head)
    {
        var lines = head.Split("\r\n");
        var requestLine = lines[0].Split(' ');
        if (requestLine.Length != 3 || !requestLine[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            return (null, "The request line is not HTTP/1.x.");

        var method = requestLine[0];
        var target = requestLine[1];
        if (string.Equals(method, "CONNECT", StringComparison.Ordinal))
            return Tunnel(target);
        return Plain(method, target, requestLine[2], lines.Skip(1));
    }

    private static (EgressRequest?, string?) Tunnel(string authority)
    {
        if (!Uri.TryCreate($"tcp://{authority}/", UriKind.Absolute, out var uri)
            || uri.IsDefaultPort
            || !string.Equals(uri.Authority, authority, StringComparison.OrdinalIgnoreCase))
            return (null, $"CONNECT needs host:port, not '{authority}'.");
        return (new EgressRequest(HostOf(uri), uri.Port, Tunnel: true, []), null);
    }

    private static (EgressRequest?, string?) Plain(string method, string target, string version, IEnumerable<string> headers)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp)
            return (null, "Only absolute http:// requests and CONNECT tunnels are proxied.");
        if (!string.IsNullOrEmpty(uri.UserInfo))
            return (null, "Credentials in the URL are not forwarded.");

        var builder = new StringBuilder()
            .Append(method).Append(' ').Append(uri.PathAndQuery).Append(' ').Append(version).Append("\r\n")
            .Append("Host: ").Append(uri.Authority).Append("\r\n");
        foreach (var header in headers.Where(line => line.Length > 0))
        {
            var colon = header.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
                return (null, "A request header is malformed.");
            var name = header[..colon].Trim();
            if (!HopByHop.Contains(name) && !string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase))
                builder.Append(header).Append("\r\n");
        }

        builder.Append("Connection: close\r\n\r\n");
        return (new EgressRequest(HostOf(uri), uri.Port, Tunnel: false, Encoding.Latin1.GetBytes(builder.ToString())), null);
    }

    private static string HostOf(Uri uri) => uri.IdnHost.Trim('[', ']').TrimEnd('.').ToLowerInvariant();
}
