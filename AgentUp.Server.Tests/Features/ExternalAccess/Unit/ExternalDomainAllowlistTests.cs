using AgentUp.Server.Features.ExternalAccess.Models;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.ExternalAccess.Unit;

[TestFixture]
public sealed class ExternalDomainAllowlistTests
{
    [Test]
    public void Parse_readsTheEpicManagersDomainsAsLowerCaseHostNames()
    {
        var allowlist = ExternalDomainAllowlist.Parse(
            $$$"""{"name":"Harbor","epicManager":{"allowedDomains":["Staging.Harbor.Test","{{{ServerDomain.StagingApiDomain}}}","{{{ServerDomain.StagingApiDomain}}}"]}}""");

        Assert.Multiple(() =>
        {
            Assert.That(allowlist.Domains, Is.EqualTo(new[] { ServerDomain.StagingDomain, ServerDomain.StagingApiDomain }));
            Assert.That(allowlist.Errors, Is.Empty);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("""{"name":"Harbor"}""")]
    [TestCase("""{"name":"Harbor","epicManager":{}}""")]
    [TestCase("""["staging.harbor.test"]""")]
    public void Parse_isEmptyWhenTheBranchDeclaresNothing(string? json)
    {
        var allowlist = ExternalDomainAllowlist.Parse(json);

        Assert.That(allowlist.Domains, Is.Empty);
    }

    [TestCase("https://staging.harbor.test", "scheme")]
    [TestCase("staging.harbor.test:8443", "scheme")]
    [TestCase("staging.harbor.test/app", "scheme")]
    [TestCase("*.harbor.test", "wildcard")]
    [TestCase("10.0.0.5", "IP addresses")]
    [TestCase("staging", "fully qualified")]
    [TestCase("app.localhost", "loopback")]
    [TestCase("", "empty")]
    [TestCase("localhost", "fully qualified")]
    [TestCase("\uFF0F.example", "not a DNS host name")]
    public void Parse_dropsAnEntryThatIsNotOneExactExternalHost(string entry, string reason)
    {
        var allowlist = ExternalDomainAllowlist.Parse(
            $$$"""{"epicManager":{"allowedDomains":["{{{entry}}}","{{{ServerDomain.StagingDomain}}}"]}}""");

        Assert.Multiple(() =>
        {
            Assert.That(allowlist.Domains, Is.EqualTo(new[] { ServerDomain.StagingDomain }));
            Assert.That(allowlist.Errors.Single(), Does.Contain(reason));
        });
    }

    [Test]
    public void Parse_dropsAnEntryThatIsNotAString()
    {
        var allowlist = ExternalDomainAllowlist.Parse(
            $$$"""{"epicManager":{"allowedDomains":[42,"{{{ServerDomain.StagingDomain}}}"]}}""");

        Assert.Multiple(() =>
        {
            Assert.That(allowlist.Domains, Is.EqualTo(new[] { ServerDomain.StagingDomain }));
            Assert.That(allowlist.Errors.Single(), Does.Contain("'42'"));
        });
    }

    [TestCase("""{"epicManager":["staging.harbor.test"]}""", "must be an object")]
    [TestCase("""{"epicManager":{"allowedDomains":"staging.harbor.test"}}""", "must be an array")]
    [TestCase("""{"epicManager":""", "not valid JSON")]
    public void Parse_reportsAMalformedSectionAndAllowsNothing(string json, string reason)
    {
        var allowlist = ExternalDomainAllowlist.Parse(json);

        Assert.Multiple(() =>
        {
            Assert.That(allowlist.Domains, Is.Empty);
            Assert.That(allowlist.Errors.Single(), Does.Contain(reason));
        });
    }

    [TestCase("STAGING.harbor.test", true)]
    [TestCase("staging.harbor.test.", true)]
    [TestCase("evil-staging.harbor.test", false)]
    [TestCase("harbor.test", false)]
    [TestCase("x.staging.harbor.test", false)]
    [TestCase(".", false)]
    [TestCase("not a host", false)]
    public void Allows_matchesExactlyTheListedHost(string host, bool allowed)
    {
        var allowlist = ExternalDomainAllowlist.Parse(
            $$$"""{"epicManager":{"allowedDomains":["{{{ServerDomain.StagingDomain}}}"]}}""");

        Assert.That(allowlist.Allows(host), Is.EqualTo(allowed));
    }
}
