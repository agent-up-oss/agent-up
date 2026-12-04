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

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
