using System.Net;
using System.Net.Sockets;
using System.Text;
using AgentUp.Server.Features.ExternalAccess.Interfaces;
using AgentUp.Server.Features.ExternalAccess.Models;

namespace AgentUp.Server.Features.ExternalAccess.Providers;

/// <summary>
/// A forward HTTP proxy on loopback. Every client connection names one destination, which is
/// authorized before anything is opened, then connected to the exact addresses the decision
/// carries. A refusal answers <c>403</c> with the reason, so a page or a tool sees why rather
/// than a hang. The proxy holds no allowlist of its own: the decision is made by its owner on
/// every connection, so an allowlist change takes effect without restarting the proxy.
/// </summary>
public sealed class EgressProxyListener : IEgressProxy
{
    private const int MaxHeadBytes = 32 * 1024;
    private static readonly TimeSpan HeadTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(60);
    private static readonly byte[] HeadEnd = "\r\n\r\n"u8.ToArray();

    private readonly TcpListener _listener;
    private readonly Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> _authorize;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _accepting;

    private EgressProxyListener(
        Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> authorize,
        ILogger logger)
    {
        _authorize = authorize;
        _logger = logger;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
        _accepting = AcceptAsync(_stop.Token);
    }

    public string Address { get; }

    public static EgressProxyListener Start(
        Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> authorize,
        ILogger logger) => new(authorize, logger);

    private async Task AcceptAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException exception)
            {
                _logger.LogDebug(exception, "Egress proxy accept failed.");
                continue;
            }

            _ = ServeAsync(client, cancellationToken);
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                await HandleAsync(client.GetStream(), cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
                _logger.LogDebug(exception, "Egress proxy connection ended.");
            }
        }
    }

    private async Task HandleAsync(NetworkStream downstream, CancellationToken cancellationToken)
    {
        var (head, leftover) = await ReadHeadAsync(downstream, cancellationToken);
        if (head is null)
        {
            await RespondAsync(downstream, 400, "Bad Request", "The proxy request head is missing or too large.", cancellationToken);
            return;
        }

        var (request, error) = EgressRequestParser.Parse(head);
        if (request is null)
        {
            await RespondAsync(downstream, 400, "Bad Request", error!, cancellationToken);
            return;
        }

        EgressDecision decision;
        try
        {
            decision = await _authorize(request.Host, request.Port, request.Tunnel, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Egress authorization failed for {Host}:{Port}.", request.Host, request.Port);
            await RespondAsync(downstream, 502, "Bad Gateway", $"Access to {request.Host} could not be checked.", cancellationToken);
            return;
        }

        if (!decision.Allowed)
        {
            _logger.LogInformation("Egress refused {Host}:{Port}: {Reason}", request.Host, request.Port, decision.Refusal);
            await RespondAsync(downstream, 403, "Forbidden", decision.Refusal ?? $"{request.Host} is not allowed.", cancellationToken);
            return;
        }

        using var upstream = await ConnectAsync(decision.Addresses, request.Port, cancellationToken);
        if (upstream is null)
        {
            await RespondAsync(downstream, 502, "Bad Gateway", $"{request.Host}:{request.Port} could not be reached.", cancellationToken);
            return;
        }

        var upstreamStream = upstream.GetStream();
        if (request.Tunnel)
            await downstream.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), cancellationToken);
        else
            await upstreamStream.WriteAsync(request.UpstreamHead, cancellationToken);
        if (leftover.Length > 0)
            await upstreamStream.WriteAsync(leftover, cancellationToken);

        using var pumping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var toUpstream = PumpAsync(downstream, upstreamStream, pumping.Token);
        var toDownstream = PumpAsync(upstreamStream, downstream, pumping.Token);
        var first = await Task.WhenAny(toUpstream, toDownstream);
        if (first == toUpstream && await toUpstream)
        {
            // The client finished sending but may still be waiting for the answer.
            upstream.Client.Shutdown(SocketShutdown.Send);
            await Task.WhenAny(toDownstream, Task.Delay(DrainTimeout, pumping.Token));
        }

        await pumping.CancelAsync();
    }

    /// <summary>
    /// Copies one direction until it ends: true when the sender finished cleanly, false when the
    /// connection broke. A client that finishes sending still gets the rest of the answer; any
    /// other end cancels the other direction.
    /// </summary>
    private static async Task<bool> PumpAsync(Stream from, Stream to, CancellationToken cancellationToken)
    {
        try
        {
            await from.CopyToAsync(to, cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<TcpClient?> ConnectAsync(IReadOnlyList<IPAddress> addresses, int port, CancellationToken cancellationToken)
    {
        foreach (var address in addresses)
        {
            var client = new TcpClient(address.AddressFamily);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);
            try
            {
                await client.ConnectAsync(address, port, timeout.Token);
                return client;
            }
            catch (Exception exception) when (exception is SocketException
                                              || (exception is OperationCanceledException
                                                  && timeout.IsCancellationRequested
                                                  && !cancellationToken.IsCancellationRequested))
            {
                client.Dispose();
            }
        }

        return null;
    }

    private static async Task<(string? Head, byte[] Leftover)> ReadHeadAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HeadTimeout);
        var buffer = new byte[MaxHeadBytes];
        var filled = 0;
        while (filled < buffer.Length)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(buffer.AsMemory(filled), timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                return (null, []);
            }

            if (read == 0)
                return (null, []);
            filled += read;
            var end = buffer.AsSpan(0, filled).IndexOf(HeadEnd);
            if (end >= 0)
            {
                var head = Encoding.Latin1.GetString(buffer, 0, end);
                return (head, buffer[(end + HeadEnd.Length)..filled]);
            }
        }

        return (null, []);
    }

    private static async Task RespondAsync(Stream stream, int status, string phrase, string message, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(message);
        var head = Encoding.Latin1.GetBytes(
            $"HTTP/1.1 {status} {phrase}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nX-Agent-Up-Egress: {status}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, cancellationToken);
        await stream.WriteAsync(body, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        // The accept loop treats cancellation and a stopped listener as its normal end.
        await _accepting;
        _stop.Dispose();
    }
}
