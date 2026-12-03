using AgentUp.Browser.Streaming.Models;

namespace AgentUp.Browser.Streaming.Tests.Features.Sessions.Unit;

[TestFixture]
public sealed class BrowserLaunchArgumentsTests
{
    [Test]
    public void Build_withoutAProxyKeepsTheDefaultNetwork()
    {
        var arguments = BrowserLaunchArguments.Build(null);

        Assert.That(arguments, Has.None.StartsWith("--proxy"));
    }

    [Test]
    public void Build_withAProxySendsEveryRequestThroughItIncludingLoopback()
    {
        var arguments = BrowserLaunchArguments.Build("http://127.0.0.1:41234");

        Assert.That(arguments, Does.Contain("--proxy-server=http://127.0.0.1:41234")
            .And.Contain("--proxy-bypass-list=<-loopback>")
            .And.Contain("--force-webrtc-ip-handling-policy=disable_non_proxied_udp"));
    }
}
