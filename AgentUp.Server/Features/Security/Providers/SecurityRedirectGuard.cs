using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AgentUp.Server.Features.Security.Providers;

/// <summary>
/// A loopback HTTP proxy that only forwards to one authority. sqlmap follows 3xx redirects
/// unconditionally and has no CLI option to stop, so a redirect could carry it from the
/// validated workspace port to any other loopback port on the Server host. The tool runs with
/// <c>--proxy</c> pointed here; every request whose absolute target is not the validated
/// authority is refused before a socket is opened, so the redirect never leaves the target.
/// </summary>
internal sealed class SecurityRedirectGuard : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly string _permittedAuthority;
    private readonly CancellationTokenSource _stop = new();
    private readonly HttpClient _upstream = new(new HttpClientHandler { AllowAutoRedirect = false });
    private readonly Task _acceptLoop;

    private SecurityRedirectGuard(TcpListener listener, string permittedAuthority)
    {
        listener.Start();
        _listener = listener;
        _permittedAuthority = permittedAuthority;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_stop.Token));
    }

    public int Port { get; }

    public string ProxyUrl => $"http://127.0.0.1:{Port}";

    public static SecurityRedirectGuard Start(string permittedAuthority) =>
        new(new TcpListener(IPAddress.Loopback, 0), permittedAuthority);

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(cancellationToken);
                _ = ServeAsync(client, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            Debug.WriteLine($"security redirect guard accept loop ended: {ex.Message}");
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
            await HandleAsync(client, cancellationToken);
    }

    private async Task HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        NetworkStream? stream = null;
        try
        {
            stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            var requestLine = await reader.ReadLineAsync(cancellationToken);
            var headers = new List<string>();
            string? line;
            while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(cancellationToken)))
                headers.Add(line!);

            if (!TryAuthorizedTarget(requestLine, out var method, out var target))
            {
                await WriteRefusal();
                return;
            }

            await ForwardAsync(method, target, headers, reader, stream, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException
                                      or OperationCanceledException or FormatException)
        {
            Debug.WriteLine($"security redirect guard dropped a request: {ex.Message}");
        }

        async Task WriteRefusal()
        {
            var body = Encoding.ASCII.GetBytes("Target is outside the security scan's permitted authority.");
            var head = $"HTTP/1.1 403 Forbidden\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            await stream!.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken);
            await stream!.WriteAsync(body, cancellationToken);
            await stream!.FlushAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The proxy only ever sees sqlmap's absolute-form requests. The authority in the request
    /// is wherever sqlmap believes it is going — after a redirect that is whatever the
    /// application's <c>Location</c> header said — so it is the value to check.
    /// </summary>
    private bool TryAuthorizedTarget(string? requestLine, out string method, out Uri target)
    {
        method = "GET";
        target = null!;
        if (requestLine is null)
            return false;
        var parts = requestLine.Split(' ');
        if (parts.Length != 3 || !HttpMethods.IsGet(parts[0]) && !HttpMethods.IsPost(parts[0])
                && !HttpMethods.IsHead(parts[0]) && !HttpMethods.IsPut(parts[0])
                && !HttpMethods.IsDelete(parts[0]) && !HttpMethods.IsOptions(parts[0]))
            return false;
        if (!Uri.TryCreate(parts[1], UriKind.Absolute, out var parsed) || !parsed.IsLoopback)
            return false;
        var host = parsed.Host.Trim('[', ']');
        var authority = host switch
        {
            "127.0.0.1" => $"127.0.0.1:{parsed.Port}",
            "localhost" => $"localhost:{parsed.Port}",
            _ => $"[{host}]:{parsed.Port}"
        };
        method = parts[0];
        target = parsed;
        return string.Equals(authority, _permittedAuthority, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ForwardAsync(
        string method, Uri target, List<string> headers, StreamReader reader, NetworkStream client, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), target);
        var contentLength = 0;
        var deferred = new List<(string Name, string Value)>();
        foreach (var header in headers.Where(candidate => candidate.IndexOf(':') > 0))
        {
            var separator = header.IndexOf(':');
            var name = header[..separator].Trim();
            var value = header[(separator + 1)..].Trim();
            if (name.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Connection", StringComparison.OrdinalIgnoreCase))
                continue;
            if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                contentLength = int.TryParse(value, out var length) ? length : 0;
            else
                deferred.Add((name, value));
        }

        if (contentLength > 0)
        {
            // The header reader may already have buffered part of the body; read through it.
            var bodyChars = new char[contentLength];
            var bodyLength = 0;
            while (bodyLength < bodyChars.Length)
            {
                var more = await reader.ReadBlockAsync(bodyChars.AsMemory(bodyLength), cancellationToken);
                if (more == 0)
                    break;
                bodyLength += more;
            }

            request.Content = new ByteArrayContent(Encoding.ASCII.GetBytes(bodyChars, 0, bodyLength));
        }

        foreach (var (name, value) in deferred)
        {
            if (!request.Headers.TryAddWithoutValidation(name, value))
                request.Content?.Headers.TryAddWithoutValidation(name, value);
        }

        using var response = await _upstream.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var responseBody = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var head = new StringBuilder($"HTTP/1.1 {(int)response.StatusCode} {response.ReasonPhrase}\r\n");
        var visibleHeaders = response.Headers.Concat(response.Content.Headers)
            .Where(entry => !entry.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase));
        foreach (var header in visibleHeaders)
        {
            foreach (var value in header.Value)
                head.Append($"{header.Key}: {value}\r\n");
        }

        head.Append("Connection: close\r\n\r\n");
        await client.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), cancellationToken);
        await client.WriteAsync(responseBody, cancellationToken);
        await client.FlushAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _acceptLoop;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            Debug.WriteLine($"security redirect guard stopped with: {ex.Message}");
        }

        _upstream.Dispose();
        _stop.Dispose();
    }
}
