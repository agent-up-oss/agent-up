using System.Text.Json;
using AgentUp.AUDebug.Features.Screens.Models;
using AgentUp.AUDebug.Features.Screens.Providers;
using AgentUp.AUDebug.Shared.Providers;

namespace AgentUp.AUDebug.Tests.Features.Screens.Provider;

/// <summary>
/// The catalog is a second statement of the design system's Assembled screens, so it is held
/// against the manifest the design-system build generates rather than trusted.
/// </summary>
[TestFixture]
public sealed class ProductScreenCatalogTests
{
    [Test]
    public void Catalog_coversEveryPageAssemblyScreenOnBothSurfaces()
    {
        var catalog = new ProductScreenCatalog();
        var documented = DocumentedScreenIds();

        var covered = catalog.Surfaces
            .SelectMany(catalog.Screens)
            .Select(screen => screen.Id)
            .ToHashSet(StringComparer.Ordinal);

        Assert.That(covered, Is.EquivalentTo(documented),
            "au-debug screens must capture exactly the screens the design system documents under Assembled screens.");
    }

    [Test]
    public void Catalog_statesWhyEachUncapturedScreenHasNoDemoState()
    {
        var catalog = new ProductScreenCatalog();

        var unavailable = catalog.Surfaces
            .SelectMany(catalog.Screens)
            .Where(screen => !screen.Available)
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(unavailable.Select(screen => screen.View),
                Is.EquivalentTo(new[] { "diagnostics", "metrics", "validation", "database" }));
            Assert.That(unavailable.All(screen => screen.UnavailableReason.Length > 0), Is.True);
            Assert.That(unavailable.All(screen => screen.Steps.Count == 0), Is.True);
            Assert.That(
                unavailable.Single(screen => screen.View == "validation").UnavailableReason,
                Does.Contain("sidebar"));
        });
    }

    [Test]
    public void Catalog_givesEveryCapturedScreenAtLeastOneInteraction()
    {
        var catalog = new ProductScreenCatalog();

        var inert = catalog.Surfaces
            .SelectMany(catalog.Screens)
            .Where(screen => screen.Available && screen.Steps.Count == 0)
            .Select(screen => screen.Id)
            .ToArray();

        Assert.That(inert, Is.Empty, "Every captured screen is captured in a used state, so every route has steps.");
    }

    [Test]
    public void Catalog_opensTheMobileChangeSheetBeforeSelectingFilesBelowItsPeek()
    {
        var taps = new ProductScreenCatalog()
            .Screens(ProductSurface.Mobile)
            .Single(screen => screen.View == "agent-git")
            .Steps
            .Where(step => step.Kind == ScreenStepKind.Tap)
            .Select(step => step.Target ?? string.Empty)
            .ToList();

        var opened = taps.IndexOf("Show all changes");
        var firstSelect = taps.FindIndex(target => target.StartsWith("Select ", StringComparison.Ordinal));
        var closed = taps.IndexOf("Show fewer changes");

        Assert.Multiple(() =>
        {
            Assert.That(opened, Is.GreaterThanOrEqualTo(0));
            Assert.That(firstSelect, Is.GreaterThan(opened));
            Assert.That(closed, Is.GreaterThan(firstSelect));
        });
    }

    [Test]
    public void Catalog_closesEachMobileSheetByTheGrabberTheSceneCarries()
    {
        var taps = new ProductScreenCatalog()
            .Screens(ProductSurface.Mobile)
            .SelectMany(screen => screen.Steps)
            .Where(step => step.Kind == ScreenStepKind.Tap)
            .Select(step => step.Target ?? string.Empty)
            .ToArray();
        var catalog = File.ReadAllText(Path.Join(Root(), "AgentUp.DesignSystem", "src", "new-ui", "catalog.html"));
        var grabbers = new[] { "Back to the repositories", "Back to the apps", "Back to files", "Member settings" };

        Assert.Multiple(() =>
        {
            // The command center has no routes to navigate: a sheet closes by its grabber.
            Assert.That(new ProductScreenCatalog().Screens(ProductSurface.Mobile).SelectMany(screen => screen.Steps)
                .Where(step => step.Kind == ScreenStepKind.Navigate), Is.Empty);
            foreach (var grabber in grabbers)
            {
                Assert.That(taps, Does.Contain(grabber));
                Assert.That(catalog, Does.Contain($"aria-label=\"{grabber}\""));
            }
        });
    }

    [Test]
    public void Catalog_promptsTheMemberChatThroughTheComposerTheChatCarries()
    {
        var chat = new ProductScreenCatalog().Screens(ProductSurface.Mobile).Single(screen => screen.Id == "mobile-chat");
        var composer = File.ReadAllText(Path.Join(Root(), "AgentUp.Chat", "src", "components", "AgentChatScreen.tsx"));
        var field = chat.Steps.Single(step => step.Kind == ScreenStepKind.Fill).Target!;

        Assert.Multiple(() =>
        {
            Assert.That(composer, Does.Contain($"accessibilityLabel=\"{field}\""));
            Assert.That(chat.Steps[^1].Target, Is.EqualTo("Send"));
        });
    }

    [Test]
    public void Catalog_sizesDesktopAndMobileForTheirOwnSurface()
    {
        var catalog = new ProductScreenCatalog();

        Assert.Multiple(() =>
        {
            Assert.That(catalog.Screens(ProductSurface.Desktop).Select(screen => screen.Width).Distinct(), Is.EqualTo(new[] { 1440 }));
            Assert.That(catalog.Screens(ProductSurface.Mobile).Select(screen => screen.Width).Distinct(), Is.EqualTo(new[] { 390 }));
        });
    }

    /// <summary>
    /// The Old UI screens that still ship - Desktop's classic shell and the connect page - and
    /// the New UI phone scenes the command center draws.
    /// </summary>
    private static IReadOnlyCollection<string> DocumentedScreenIds()
    {
        using var screenshots = JsonDocument.Parse(File.ReadAllText(Path.Join(Root(), "AgentUp.DesignSystem", "dist", "web", "screenshots.json")));
        using var newUi = JsonDocument.Parse(File.ReadAllText(Path.Join(Root(), "AgentUp.DesignSystem", "dist", "web", "new-ui.json")));
        var oldUi = screenshots.RootElement.GetProperty("scenes").EnumerateArray().Select(scene => scene.GetProperty("id").GetString()!);
        var phone = newUi.RootElement.GetProperty("scenes").EnumerateArray()
            .Select(scene => scene.GetProperty("id").GetString()!)
            .Where(id => id.StartsWith("mobile-", StringComparison.Ordinal));
        return [.. oldUi, .. phone];
    }

    private static string Root()
        => RepositoryRootProvider.Find(TestContext.CurrentContext.TestDirectory)
           ?? throw new InvalidOperationException("Could not find the repository root.");
}
