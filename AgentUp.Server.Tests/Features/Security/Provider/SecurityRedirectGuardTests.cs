using System.Net;
using System.Net.Sockets;
using AgentUp.Server.Features.Security.Providers;

namespace AgentUp.Server.Tests.Features.Security.Provider;

[TestFixture]
public sealed class SecurityRedirectGuardTests
{
    [Test]
    [CancelAfter(30_000)]
    public async Task Serves_the_permitted_authority_and_refuses_every_other_target_without_connecting()
    {
        var permitted = FreePort();
        var elsewhere = FreePort();
        long requests = 0;
        using var upstream = new HttpListener();
        upstream.Prefixes.Add($"http://127.0.0.1:{permitted}/");
        upstream.Start();
        var serving = Task.Run(async () =>
        {
            while (upstream.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await upstream.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                Interlocked.Increment(ref requests);
                var body = System.Text.Encoding.UTF8.GetBytes("hello-upstream");
                context.Response.ContentType = "text/plain";
                context.Response.ContentLength64 = body.Length;
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.Close();
            }
        });

        await using var guard = SecurityRedirectGuard.Start($"127.0.0.1:{permitted}");

        var through = await SendViaGuardAsync(guard, $"http://127.0.0.1:{permitted}/items");
        var diverted = await SendViaGuardAsync(guard, $"http://127.0.0.1:{elsewhere}/elsewhere");
        var external = await SendViaGuardAsync(guard, "http://example.test/items");

        upstream.Stop();
        await serving;

        Assert.Multiple(() =>
        {
            Assert.That(through.Status, Is.EqualTo(200));
            Assert.That(through.Body, Is.EqualTo("hello-upstream"));
            Assert.That(diverted.Status, Is.EqualTo(403));
            Assert.That(external.Status, Is.EqualTo(403));
            Assert.That(Interlocked.Read(ref requests), Is.EqualTo(1));
        });
    }

    [Test]
    [CancelAfter(30_000)]
    public async Task Forwards_body_headers_and_every_read_method_and_refuses_the_rest([Values("GET", "POST", "HEAD", "PUT", "DELETE", "OPTIONS")] string method)
    {
        var permitted = FreePort();
        using var upstream = new HttpListener();
        upstream.Prefixes.Add($"http://127.0.0.1:{permitted}/");
        upstream.Start();
        string? seenBody = null;
        var serving = Task.Run(async () =>
        {
            while (upstream.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await upstream.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                using var reader = new System.IO.StreamReader(context.Request.InputStream);
                seenBody = context.Request.HasEntityBody ? await reader.ReadToEndAsync() : null;
                context.Response.AppendHeader("X-Upstream", "yes");
                context.Response.AppendHeader("Connection", "keep-alive");
                var body = System.Text.Encoding.UTF8.GetBytes($"ok-{context.Request.HttpMethod}");
                context.Response.ContentType = "text/plain";
                context.Response.ContentLength64 = body.Length;
                await context.Response.OutputStream.WriteAsync(body);
                context.Response.Close();
            }
        });

        await using var guard = SecurityRedirectGuard.Start($"127.0.0.1:{permitted}");
        var request = method == "HEAD"
            ? $"{method} http://127.0.0.1:{permitted}/items HTTP/1.1\r\nProxy-Connection: keep-alive\r\n\r\n"
            : $"{method} http://127.0.0.1:{permitted}/items HTTP/1.1\r\nProxy-Connection: keep-alive\r\nContent-Length: 7\r\n\r\npayload";
        var send = SendRawViaGuardAsync(guard, request);
        var winner = await Task.WhenAny(send, Task.Delay(10_000));
        Assert.That(winner, Is.SameAs(send), "raw request through the guard timed out");
        var (status, bodyText) = await send;

        upstream.Stop();
        var done = await Task.WhenAny(serving, Task.Delay(10_000));
        Assert.That(done, Is.SameAs(serving), "the upstream serving task did not stop");
        await serving;

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(seenBody, Is.EqualTo(method == "HEAD" ? null : "payload"));
            if (method != "HEAD")
                Assert.That(bodyText, Does.Contain($"ok-{method}"));
        });
    }

    [Test]
    [CancelAfter(30_000)]
    public async Task Refuses_methods_and_request_lines_the_proxy_does_not_understand()
    {
        var permitted = FreePort();
        await using var guard = SecurityRedirectGuard.Start($"127.0.0.1:{permitted}");

        var trace = await SendRawViaGuardAsync(guard, $"TRACE http://127.0.0.1:{permitted}/ HTTP/1.1\r\n\r\n");
        var originForm = await SendRawViaGuardAsync(guard, "GET /items HTTP/1.1\r\nHost: example.test\r\n\r\n");
        var malformed = await SendRawViaGuardAsync(guard, "GARBAGE\r\n\r\n");

        Assert.Multiple(() =>
        {
            Assert.That(trace.Item1, Is.EqualTo(403));
            Assert.That(originForm.Item1, Is.EqualTo(403));
            Assert.That(malformed.Item1, Is.EqualTo(403));
        });
    }

    [Test]
    [CancelAfter(30_000)]
    public async Task Stops_reading_a_body_the_client_never_finishes_sending()
    {
        var permitted = FreePort();
        using var upstream = new HttpListener();
        upstream.Prefixes.Add($"http://127.0.0.1:{permitted}/");
        upstream.Start();
        var serving = Task.Run(async () =>
        {
            while (upstream.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await upstream.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                var received = new byte[64];
                var total = 0;
                using var eof = new CancellationTokenSource(2000);
                while (total < received.Length)
                {
                    try
                    {
                        var more = await context.Request.InputStream.ReadAsync(received.AsMemory(total), eof.Token);
                        if (more == 0)
                            break;
                        total += more;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (IOException)
                    {
                        break;
                    }
                }

                context.Response.StatusCode = total == 7 ? 200 : 400;
                context.Response.ContentLength64 = 0;
                context.Response.Close();
            }
        });

        await using var guard = SecurityRedirectGuard.Start($"127.0.0.1:{permitted}");

        using var socket = new TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, GuardPort(guard));
        var stream = socket.GetStream();
        var head = System.Text.Encoding.ASCII.GetBytes($"POST http://127.0.0.1:{permitted}/items HTTP/1.1\r\nContent-Length: 64\r\n\r\npartial");
        await stream.WriteAsync(head);
        await stream.FlushAsync();
        socket.Client.Shutdown(SocketShutdown.Send);
        var buffer = new byte[4096];
        var read = await stream.ReadAsync(buffer);

        upstream.Stop();
        await serving;

        Assert.Multiple(() =>
        {
            Assert.That(read, Is.GreaterThan(0));
            Assert.That(System.Text.Encoding.ASCII.GetString(buffer, 0, read), Does.StartWith("HTTP/1.1 200"));
        });
    }

    private static async Task<(int Status, string Body)> SendViaGuardAsync(SecurityRedirectGuard guard, string url)
    {
        var handler = new HttpClientHandler
        {
            Proxy = new WebProxy(guard.ProxyUrl),
            UseProxy = true,
            AllowAutoRedirect = false
        };
        using var client = new HttpClient(handler);
        using var response = await client.GetAsync(url);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<(int Status, string Body)> SendRawViaGuardAsync(SecurityRedirectGuard guard, string request)
    {
        using var socket = new TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, GuardPort(guard));
        var stream = socket.GetStream();
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(request));
        await stream.FlushAsync();
        var buffer = new byte[4096];
        var received = new MemoryStream();
        string text = string.Empty;
        int split = -1;
        int contentLength = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
                break;
            received.Write(buffer, 0, read);
            text = System.Text.Encoding.ASCII.GetString(received.ToArray());
            split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (split < 0)
                continue;
            var lengthMatch = System.Text.RegularExpressions.Regex.Match(
                text[..split], "Content-Length: (\\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            contentLength = lengthMatch.Success ? int.Parse(lengthMatch.Groups[1].Value) : 0;
            if (text.Length - split - 4 >= contentLength)
                break;
        }

        var status = int.TryParse(text.Split(' ')[1], out var code) ? code : -1;
        return (status, split >= 0 ? text[(split + 4)..] : string.Empty);
    }

    private static int GuardPort(SecurityRedirectGuard guard) => new Uri(guard.ProxyUrl).Port;

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
