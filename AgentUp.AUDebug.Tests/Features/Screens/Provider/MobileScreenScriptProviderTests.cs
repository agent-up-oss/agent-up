using AgentUp.AUDebug.Features.Screens.Providers;

namespace AgentUp.AUDebug.Tests.Features.Screens.Provider;

[TestFixture]
public sealed class MobileScreenScriptProviderTests
{
    [Test]
    public void Navigate_routesInsideTheAppRatherThanReloadingIt()
    {
        var script = MobileScreenScriptProvider.Navigate("/workspace/bob/git/review");

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("pushState"));
            Assert.That(script, Does.Contain("popstate"));
            Assert.That(script, Does.Not.Contain("location.href ="));
        });
    }

    [Test]
    public void Locate_prefersAnExactLabelOverAPrefix()
    {
        var script = MobileScreenScriptProvider.Locate("Commit");

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("read(node) === want"));
            Assert.That(script, Does.Contain("startsWith(want)"));
            Assert.That(script, Does.Contain("exact.length > 0"));
        });
    }

    [Test]
    public void Locate_fallsBackToContainedTextOnlyWhenNothingStartsWithIt()
    {
        var script = MobileScreenScriptProvider.Locate("1 failed");

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("prefixed.length > 0 ? prefixed"));
            Assert.That(script, Does.Contain("includes(want)"));
        });
    }

    [Test]
    public void Locate_onlyReturnsAPointThatHitTestsToTheElement()
    {
        var script = MobileScreenScriptProvider.Locate("Close sidebar");

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("elementFromPoint"));
            Assert.That(script, Does.Contain("target.contains(hit)"));
            Assert.That(script, Does.Contain("activeElement.blur"));
            Assert.That(script, Does.Contain("scrollIntoView"));
        });
    }

    [Test]
    public void Locate_prefersAMatchOnScreenOverOneOnAHiddenEarlierPage()
    {
        var script = MobileScreenScriptProvider.Locate("Select apps/storefront/PromoBanner2.tsx");

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("[...innermost.filter(shown), ...matches.filter(shown)]"));
            Assert.That(script, Does.Contain("rect.width > 0 && rect.height > 0"));
            // A covered match with the same name is skipped for the next one a tap reaches.
            Assert.That(script, Does.Contain("for (const target of candidates)"));
        });
    }

    [Test]
    public void FocusField_matchesPlaceholderOrAccessibleLabel()
    {
        var script = MobileScreenScriptProvider.FocusField(MobileScreenSurface.ConnectFieldLabel);

        Assert.Multiple(() =>
        {
            Assert.That(script, Does.Contain("placeholder"));
            Assert.That(script, Does.Contain("aria-label"));
            Assert.That(script, Does.Contain($"\"{MobileScreenSurface.ConnectFieldLabel}\""));
        });
    }
}
