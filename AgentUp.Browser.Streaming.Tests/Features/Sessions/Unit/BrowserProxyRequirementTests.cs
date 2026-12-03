using AgentUp.Browser.Streaming.Models;

namespace AgentUp.Browser.Streaming.Tests.Features.Sessions.Unit;

[TestFixture]
public sealed class BrowserProxyRequirementTests
{
    private const string Proxy = "http://127.0.0.1:40001";

    [Test]
    public void ANavigationApprovedUnderAProxyRunsInASessionThatStillUsesIt() =>
        Assert.That(BrowserProxyRequirement.Refusal(Navigate(Proxy), Proxy), Is.Null);

    [TestCase(null)]
    [TestCase("http://127.0.0.1:40002")]
    public void ANavigationApprovedUnderAProxyIsRefusedInASessionWithoutIt(string? sessionProxy) =>
        Assert.That(BrowserProxyRequirement.Refusal(Navigate(Proxy), sessionProxy), Does.Contain("external access changed"));

    [TestCase(null)]
    [TestCase(Proxy)]
    public void ANavigationThatNeedsNoProxyRunsInAnySession(string? sessionProxy) =>
        Assert.That(BrowserProxyRequirement.Refusal(Navigate(null), sessionProxy), Is.Null);

    private static BrowserCommandDto Navigate(string? requiredProxy) =>
        new(Guid.NewGuid(), "workspace", BrowserCommandKind.Navigate, "https://staging.harbor.test/", null, null, null, 10_000,
            RequiredProxy: requiredProxy);
}
