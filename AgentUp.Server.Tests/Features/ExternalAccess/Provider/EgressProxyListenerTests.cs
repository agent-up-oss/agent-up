using System.Net;
using System.Net.Sockets;
using System.Text;
using AgentUp.Server.Features.ExternalAccess.Models;
using AgentUp.Server.Features.ExternalAccess.Providers;
using AgentUp.Server.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Provider;

/// <summary>
/// The proxy over real sockets: an upstream on loopback stands in for the deployed host, and the
/// authorizer decides which addresses the named host may reach, as the service does.
/// </summary>
[TestFixture]
public sealed class EgressProxyListenerTests
{
    [Test]
    public async Task APlainRequestIsForwardedInOriginFormToTheAuthorizedAddress()
    {
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        await using var proxy = Proxy(Allow(ServerDomain.StagingDomain));
        var answering = AnswerOnceAsync(upstream, "HTTP/1.1 200 OK\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello");

        var reply = await SendAsync(proxy.Address,
            $"GET http://{ServerDomain.StagingDomain}:{Port(upstream)}/epics HTTP/1.1\r\nHost: {ServerDomain.StagingDomain}\r\nProxy-Connection: keep-alive\r\n\r\n");
        var received = await answering;

        Assert.Multiple(() =>
        {
            Assert.That(reply, Does.StartWith("HTTP/1.1 200 OK").And.EndWith("hello"));
            Assert.That(received, Does.StartWith("GET /epics HTTP/1.1\r\n").And.Contain("Connection: close"));
            Assert.That(received, Does.Not.Contain("Proxy-Connection"));
        });
    }

    [Test]
    public async Task ATunnelCarriesTheClientsBytesBothWaysAfterItIsEstablished()
    {
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        await using var proxy = Proxy(Allow(ServerDomain.StagingApiDomain));
        var echoing = EchoOnceAsync(upstream);

        using var client = await ConnectAsync(proxy.Address);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {ServerDomain.StagingApiDomain}:{Port(upstream)} HTTP/1.1\r\n\r\n"));
        var established = await ReadUntilAsync(stream, "\r\n\r\n");
        await stream.WriteAsync("ping"u8.ToArray());
        var echoed = await ReadUntilAsync(stream, "ping");
        await echoing;

        Assert.Multiple(() =>
        {
            Assert.That(established, Does.StartWith("HTTP/1.1 200"));
            Assert.That(echoed, Is.EqualTo("ping"));
        });
    }

    [Test]
    public async Task ARefusedHostIsAnsweredForbiddenWithTheReasonAndNeverConnected()
    {
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        await using var proxy = Proxy(Allow(ServerDomain.StagingDomain));

        var reply = await SendAsync(proxy.Address, $"CONNECT {ServerDomain.UnlistedDomain}:{Port(upstream)} HTTP/1.1\r\n\r\n");

        Assert.Multiple(() =>
        {
            Assert.That(reply, Does.StartWith("HTTP/1.1 403").And.Contain($"{ServerDomain.UnlistedDomain} is not allowed"));
            Assert.That(upstream.Pending(), Is.False, "a refused destination is never dialled");
        });
    }

    [Test]
    public async Task ARequestThatIsNotForAProxyIsABadRequest()
    {
        await using var proxy = Proxy(Allow(ServerDomain.StagingDomain));

        var reply = await SendAsync(proxy.Address, "GET / HTTP/1.1\r\nHost: anything\r\n\r\n");

        Assert.That(reply, Does.StartWith("HTTP/1.1 400"));
    }

    [Test]
    public async Task AnAuthorizedHostThatDoesNotAnswerIsABadGateway()
    {
        int closed;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            closed = Port(probe);
        }

        await using var proxy = Proxy(Allow(ServerDomain.StagingDomain));

        var reply = await SendAsync(proxy.Address, $"CONNECT {ServerDomain.StagingDomain}:{closed} HTTP/1.1\r\n\r\n");

        Assert.That(reply, Does.StartWith("HTTP/1.1 502").And.Contain("could not be reached"));
    }

    [Test]
    public async Task AClientThatClosesBeforeFinishingItsHeadIsABadRequest()
    {
        await using var proxy = Proxy(Allow(ServerDomain.StagingDomain));
        using var client = await ConnectAsync(proxy.Address);
        var stream = client.GetStream();

        await stream.WriteAsync("CONNECT staging"u8.ToArray());
        client.Client.Shutdown(SocketShutdown.Send);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var reply = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(reply, Does.StartWith("HTTP/1.1 400"));
    }

    [Test]
    public async Task AHeadThatNeverEndsIsABadRequestOnceItOutgrowsTheLimit()
    {
        await using var proxy = Proxy(Allow(ServerDomain.StagingDomain));
        using var client = await ConnectAsync(proxy.Address);
        var stream = client.GetStream();

        var head = "GET http://staging.harbor.test/ HTTP/1.1\r\nX-Pad: ";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head + new string('a', (32 * 1024) - head.Length)));
        var reply = await ReadUntilAsync(stream, "too large");

        Assert.That(reply, Does.StartWith("HTTP/1.1 400"));
    }

    [Test]
    public async Task AClientThatStopsSendingAfterItsRequestStillGetsTheWholeAnswer()
    {
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        upstream.Start();
        await using var proxy = Proxy(Allow(ServerDomain.StagingDomain));
        var answering = AnswerAfterClientFinishesAsync(upstream, "HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\nlater");

        using var client = await ConnectAsync(proxy.Address);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET http://{ServerDomain.StagingDomain}:{Port(upstream)}/ HTTP/1.1\r\n\r\n"));
        client.Client.Shutdown(SocketShutdown.Send);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var reply = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await answering;

        Assert.That(reply, Does.StartWith("HTTP/1.1 200 OK").And.EndWith("later"));
    }

    [Test]
    public async Task AnAuthorizerThatFailsIsABadGatewayRatherThanADroppedConnection()
    {
        await using var proxy = Proxy((_, _, _, _) => throw new InvalidOperationException("git could not start"));

        var reply = await SendAsync(proxy.Address, $"CONNECT {ServerDomain.StagingDomain}:443 HTTP/1.1\r\n\r\n");

        Assert.That(reply, Does.StartWith("HTTP/1.1 502").And.Contain("could not be checked"));
    }

    [Test]
    public async Task TheAuthorizerIsToldWhetherTheConnectionIsATunnel()
    {
        var seen = new List<bool>();
        await using var proxy = Proxy((_, _, tunnel, _) =>
        {
            seen.Add(tunnel);
            return ValueTask.FromResult(EgressDecision.Refuse("no"));
        });

        await SendAsync(proxy.Address, $"CONNECT {ServerDomain.StagingDomain}:443 HTTP/1.1\r\n\r\n");
        await SendAsync(proxy.Address, $"GET http://{ServerDomain.StagingDomain}/ HTTP/1.1\r\n\r\n");

        Assert.That(seen, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public async Task TheFactoryStartsAProxyOnLoopback()
    {
        await using var proxy = new EgressProxyFactory(NullLogger<EgressProxyListener>.Instance).Start(Allow(ServerDomain.StagingDomain));

        Assert.That(proxy.Address, Does.Match(@"^http://127\.0\.0\.1:\d+$"));
    }

    private static Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> Allow(string host) =>
        (requested, _, _, _) => ValueTask.FromResult(requested == host
            ? EgressDecision.Allow([IPAddress.Loopback])
            : EgressDecision.Refuse($"{requested} is not allowed."));

    private static EgressProxyListener Proxy(Func<string, int, bool, CancellationToken, ValueTask<EgressDecision>> authorize) =>
        EgressProxyListener.Start(authorize, NullLogger.Instance);

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private static async Task<TcpClient> ConnectAsync(string proxyAddress)
    {
        var uri = new Uri(proxyAddress);
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, uri.Port);
        return client;
    }

    private static async Task<string> SendAsync(string proxyAddress, string request)
    {
        using var client = await ConnectAsync(proxyAddress);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task<string> AnswerOnceAsync(TcpListener upstream, string response)
    {
        using var accepted = await upstream.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var stream = accepted.GetStream();
        var request = await ReadUntilAsync(stream, "\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response));
        return request;
    }

    /// <summary>Answers only once the proxy has passed on the client's end of sending.</summary>
    private static async Task AnswerAfterClientFinishesAsync(TcpListener upstream, string response)
    {
        using var accepted = await upstream.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var stream = accepted.GetStream();
        var buffer = new byte[4096];
        int read;
        do
            read = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        while (read > 0);

        await stream.WriteAsync(Encoding.ASCII.GetBytes(response));
    }

    private static async Task EchoOnceAsync(TcpListener upstream)
    {
        using var accepted = await upstream.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var stream = accepted.GetStream();
        var received = await ReadUntilAsync(stream, "ping");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(received));
    }

    private static async Task<string> ReadUntilAsync(Stream stream, string marker)
    {
        var buffer = new byte[4096];
        var text = new StringBuilder();
        while (!text.ToString().Contains(marker, StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            if (read == 0)
                break;
            text.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        return text.ToString();
    }
}
