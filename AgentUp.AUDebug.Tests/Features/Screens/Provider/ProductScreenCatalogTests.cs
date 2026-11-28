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
            .Single(screen => screen.View == "git")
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
    public void Catalog_leavesInnerMobilePagesByRoutingInsteadOfTheBackControl()
    {
        var taps = new ProductScreenCatalog()
            .Screens(ProductSurface.Mobile)
            .SelectMany(screen => screen.Steps)
            .Where(step => step.Kind == ScreenStepKind.Tap)
            .Select(step => step.Target)
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(taps, Does.Contain("Open Codex"));
            Assert.That(taps, Does.Not.Contain("Go back"));
            Assert.That(taps, Does.Not.Contain("Codex"));
        });
    }

    [Test]
    public void Catalog_leavesTheMobileDiffByTheControlTheDiffPageCarries()
    {
        var taps = new ProductScreenCatalog()
            .Screens(ProductSurface.Mobile)
            .Single(screen => screen.View == "history")
            .Steps
            .Where(step => step.Kind == ScreenStepKind.Tap)
            .Select(step => step.Target)
            .ToArray();
        var root = RepositoryRootProvider.Find(TestContext.CurrentContext.TestDirectory)
                   ?? throw new InvalidOperationException("Could not find the repository root.");
        var view = File.ReadAllText(Path.Join(root, "AgentUp.Mobile", "src", "features", "git", "components", "GitDiffView.tsx"));

        Assert.Multiple(() =>
        {
            Assert.That(taps[0], Is.EqualTo(ProductScreenCatalog.BackToChanges));
            Assert.That(view, Does.Contain($"accessibilityLabel=\"{ProductScreenCatalog.BackToChanges}\""));
            // The list comes back resting at its peek, so the commit follows at once.
            Assert.That(taps[1], Is.EqualTo("Commit +2"));
        });
    }

    [Test]
    public void Catalog_sendsTheFirstMobilePromptAndSteersWithTheSecond()
    {
        var agents = new ProductScreenCatalog().Screens(ProductSurface.Mobile).Single(screen => screen.Id == "mobile-agents");

        // The chat composer reads Steer while a turn runs; the second prompt is sent mid-run.
        var actions = agents.Steps
            .Where(step => step.Kind == ScreenStepKind.Tap && step.Target is "Send" or "Steer")
            .Select(step => step.Target);

        Assert.That(actions, Is.EqualTo(new[] { "Send", "Steer" }));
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

    private static IReadOnlyCollection<string> DocumentedScreenIds()
    {
        var root = RepositoryRootProvider.Find(TestContext.CurrentContext.TestDirectory)
                   ?? throw new InvalidOperationException("Could not find the repository root.");
        var manifest = Path.Join(root, "AgentUp.DesignSystem", "dist", "web", "screenshots.json");
        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        return document.RootElement.GetProperty("scenes")
            .EnumerateArray()
            .Select(scene => scene.GetProperty("id").GetString()!)
            .ToArray();
    }
}
