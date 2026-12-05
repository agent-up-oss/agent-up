using AgentUp.Server.Features.Ports.Models;
using AgentUp.Server.Features.Security.Models;

namespace AgentUp.Server.Tests.Features.Security.Unit;

[TestFixture]
public sealed class SecurityTargetTests
{
    private static readonly WorkspacePortRange Range = new(10000, 10099);

    [Test]
    public void TryParse_accepts_a_loopback_url_inside_the_workspace_range()
    {
        var accepted = SecurityTarget.TryParse("http://127.0.0.1:10001/login?next=1", Range, out var target, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.True);
            Assert.That(target!.BaseUrl, Is.EqualTo("http://127.0.0.1:10001"));
            Assert.That(target.Path, Is.EqualTo("/login?next=1"));
            Assert.That(error, Is.Null);
        });
    }

    [Test]
    public void TryParse_accepts_loopback_spellings_a_browser_handed_the_user()
    {
        var named = SecurityTarget.TryParse("http://localhost:10005/", Range, out var localhost, out _);
        var v6 = SecurityTarget.TryParse("http://[::1]:10005/", Range, out var loopback6, out _);

        Assert.Multiple(() =>
        {
            Assert.That(named && v6, Is.True);
            Assert.That(localhost!.Host, Is.EqualTo("localhost"));
            Assert.That(loopback6!.Port, Is.EqualTo(10005));
        });
    }

    [Test]
    public void TryParse_refuses_a_host_the_workspace_does_not_own()
    {
        var accepted = SecurityTarget.TryParse("http://db.internal:10001/", Range, out _, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.False);
            Assert.That(error, Does.Contain("not loopback"));
        });
    }

    [Test]
    public void TryParse_refuses_a_port_outside_the_range_and_names_the_range()
    {
        var accepted = SecurityTarget.TryParse("http://127.0.0.1:8080/", Range, out _, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.False);
            Assert.That(error, Does.Contain("10000-10099"));
        });
    }

    [TestCase("not a url")]
    [TestCase("ftp://127.0.0.1:10001/")]
    [TestCase("")]
    public void TryParse_refuses_targets_that_are_not_absolute_http_urls(string url)
    {
        var accepted = SecurityTarget.TryParse(url, Range, out _, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(accepted, Is.False);
            Assert.That(error, Does.Contain("absolute http or https URL"));
        });
    }
}
