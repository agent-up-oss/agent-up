using System.Text;
using AgentUp.Server.Features.ExternalAccess.Providers;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Provider;

[TestFixture]
public sealed class EgressRequestParserTests
{
    [Test]
    public void Parse_readsATunnelsHostAndPort()
    {
        var (request, _) = EgressRequestParser.Parse($"CONNECT {ServerDomain.StagingApiDomain}:443 HTTP/1.1\r\nHost: {ServerDomain.StagingApiDomain}:443");

        Assert.Multiple(() =>
        {
            Assert.That(request!.Host, Is.EqualTo(ServerDomain.StagingApiDomain));
            Assert.That(request.Port, Is.EqualTo(443));
            Assert.That(request.Tunnel, Is.True);
        });
    }

    [Test]
    public void Parse_rewritesPlainHttpToOriginFormAndClosesTheConnectionAfterIt()
    {
        var (request, _) = EgressRequestParser.Parse(
            $"GET http://{ServerDomain.StagingDomain}/epics?id=4 HTTP/1.1\r\nHost: {ServerDomain.StagingDomain}\r\nProxy-Connection: keep-alive\r\nConnection: keep-alive\r\nAccept: */*");
        var head = Encoding.Latin1.GetString(request!.UpstreamHead);

        Assert.Multiple(() =>
        {
            Assert.That(request.Port, Is.EqualTo(80));
            Assert.That(head, Does.StartWith("GET /epics?id=4 HTTP/1.1\r\n"));
            Assert.That(head, Does.Contain("Accept: */*\r\n").And.EndWith("Connection: close\r\n\r\n"));
            Assert.That(head, Does.Not.Contain("keep-alive"));
        });
    }

    [Test]
    public void Parse_replacesTheClientsHostWithTheAuthorityThatIsChecked()
    {
        var (request, _) = EgressRequestParser.Parse(
            $"GET http://{ServerDomain.StagingDomain}:8080/ HTTP/1.1\r\nHost: {ServerDomain.UnlistedDomain}\r\nhost: {ServerDomain.UnlistedDomain}");
        var head = Encoding.Latin1.GetString(request!.UpstreamHead);

        Assert.Multiple(() =>
        {
            Assert.That(request.Host, Is.EqualTo(ServerDomain.StagingDomain));
            Assert.That(head, Does.StartWith($"GET / HTTP/1.1\r\nHost: {ServerDomain.StagingDomain}:8080\r\n"));
            Assert.That(head, Does.Not.Contain(ServerDomain.UnlistedDomain));
        });
    }

    [TestCase("GET /epics HTTP/1.1", "absolute")]
    [TestCase("GET https://staging.harbor.test/ HTTP/1.1", "absolute")]
    [TestCase("GET http://user:pw@staging.harbor.test/ HTTP/1.1", "Credentials")]
    [TestCase("CONNECT staging.harbor.test HTTP/1.1", "host:port")]
    [TestCase("CONNECT staging.harbor.test:443/x HTTP/1.1", "host:port")]
    [TestCase("garbage", "HTTP/1.x")]
    [TestCase("GET http:// HTTP/1.1", "absolute")]
    [TestCase("GET http://staging.harbor.test/ HTTP/1.1\r\nno colon here", "malformed")]
    public void Parse_refusesWhatIsNotAForwardProxyRequest(string requestLine, string reason)
    {
        var (request, error) = EgressRequestParser.Parse(requestLine);

        Assert.Multiple(() =>
        {
            Assert.That(request, Is.Null);
            Assert.That(error, Does.Contain(reason));
        });
    }
}
