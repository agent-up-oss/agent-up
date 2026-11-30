using AgentUp.AUDebug.Features.Host.DTOs;
using AgentUp.AUDebug.Features.Screens.DTOs;
using AgentUp.AUDebug.Features.Screens.Interfaces;
using AgentUp.AUDebug.Features.Screens.Models;

namespace AgentUp.AUDebug.Features.Screens.Providers;

/// <summary>
/// The page-assembly screens and the route that leaves each one in a used state.
/// </summary>
/// <remarks>
/// The screen set is the one the design system documents under Assembled screens; the ids
/// match its scenes, and <c>ProductScreenCatalogTests</c> fails if the two drift apart.
/// <para>
/// Routes are ordered and cumulative. Prompting the agent makes the Demo backend add a file
/// to the working tree, so Git is captured after Agent and already shows that file; the
/// commit the Git route composes is what History is captured after. Changing the order
/// changes what the later screens show.
/// </para>
/// <para>
/// Four Desktop screens are marked unavailable. Demo has no Database, Diagnostics, or
/// Metrics tab, and Validation is a collapsed sidebar on the selected application rather
/// than a dedicated screen. They stay listed, with their reason, rather than being
/// dropped, so a run still accounts for every documented screen.
/// </para>
/// </remarks>
public sealed class ProductScreenCatalog : IProductScreenCatalog
{
    private const string DemoHidesTab =
        "The Demo connection reports no Database, Diagnostics, or Metrics entitlement, "
        + "so Desktop does not build this tab. Capture it against a real Server workspace.";

    private const string ValidationIsSidebar =
        "Desktop validation is a collapsed sidebar on the selected application, not a dedicated tab, "
        + "so there is no Validation screen to photograph on Demo.";

    private const string FirstPrompt = "What is running in this workspace?";
    private const string SecondPrompt = "Add a promo banner to the storefront.";
    private const string CommitMessage = "feat(storefront): add the weekly promo banner";
    private const string ProductGridPath = "apps/storefront/ProductGrid.tsx";

    private const string ShowAllChanges = "Show all changes";
    private const string DemoRepository = "example/repository";
    private const string DemoMember = "Bob";
    private const string BackToRepositories = "Back to the repositories";
    private const string BackToApps = "Back to the apps";
    private const string BackToFiles = "Back to files";
    private const string MessageTheAgent = "Message the agent";
    /// <summary>The member's own Settings tab, named apart from the team's Settings tab under it.</summary>
    private const string MemberSettings = "Member settings";
    private const string ShowFewerChanges = "Show fewer changes";

    public IReadOnlyList<string> Surfaces => [ProductSurface.Desktop, ProductSurface.Mobile];

    public IReadOnlyList<ProductScreenDto> Screens(string surface)
        => surface == ProductSurface.Desktop ? Desktop() : Mobile();

    private static IReadOnlyList<ProductScreenDto> Desktop() =>
    [
        DesktopScreen("sign-in", "Desktop sign-in",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.SignInUrlFieldX, DesktopScreenGeometry.SignInUrlFieldY),
            ScreenStepDto.Key("ctrl+a"),
            ScreenStepDto.Type(DebugLayout.DemoServerUrl),
            ScreenStepDto.Settle(800)
        ]),
        DesktopScreen("workspaces", "Desktop workspaces",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.SignInDemoRowX, DesktopScreenGeometry.SignInDemoRowY, 3000)
        ]),
        DesktopScreen("agents", "Desktop Agent",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.AgentTabX, DesktopScreenGeometry.TabRowY, 2000),
            .. Prompt(FirstPrompt),
            .. Prompt(SecondPrompt)
        ]),
        DesktopScreen("applications", "Desktop applications",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.StorefrontTabX, DesktopScreenGeometry.TabRowY, 4000),
            ScreenStepDto.Click(DesktopScreenGeometry.StorefrontFirstAddToCartX, DesktopScreenGeometry.StorefrontFirstAddToCartY, 1500),
            ScreenStepDto.Click(DesktopScreenGeometry.StorefrontSecondAddToCartX, DesktopScreenGeometry.StorefrontSecondAddToCartY, 1500)
        ]),
        DesktopScreen("console", "Desktop console",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.ConsoleSubTabX, DesktopScreenGeometry.SubTabRowY, 1500)
        ]),
        // Files sits between Console and Git: it reads the tree the Agent route already changed
        // and leaves nothing behind that Git's row positions depend on, because the edit is not saved.
        DesktopScreen("files", "Desktop Files",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.FilesTabX, DesktopScreenGeometry.TabRowY, 2500),
            ScreenStepDto.Click(DesktopScreenGeometry.FilesTreeNameX, DesktopScreenGeometry.FilesTreeRowY(0), 1500),
            ScreenStepDto.Click(DesktopScreenGeometry.FilesTreeNameX, DesktopScreenGeometry.FilesTreeRowY(2), 1500)
        ]),
        DesktopScreen("file", "Desktop file page",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.FilesTreeNameX, DesktopScreenGeometry.FilesTreeRowY(5), 2500),
            ScreenStepDto.Click(DesktopScreenGeometry.FileEditorTextX, DesktopScreenGeometry.FileEditorTextY),
            ScreenStepDto.Key("ctrl+End"),
            ScreenStepDto.Type("// featured goods rotate weekly"),
            ScreenStepDto.Settle(800)
        ]),
        DesktopScreen("git", "Desktop Git changes",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.GitTabX, DesktopScreenGeometry.TabRowY, 3000),
            ScreenStepDto.Click(DesktopScreenGeometry.GitTreeCheckboxX, AgentFileRow(0)),
            ScreenStepDto.Click(DesktopScreenGeometry.GitTreeCheckboxX, AgentFileRow(1)),
            ScreenStepDto.Click(DesktopScreenGeometry.GitCommitMessageX, DesktopScreenGeometry.GitCommitMessageY),
            ScreenStepDto.Type(CommitMessage),
            ScreenStepDto.Settle(800)
        ]),
        DesktopScreen("file-viewer", "Desktop file viewer",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.GitTreeNameX, AgentFileRow(0), 2500),
            ScreenStepDto.Click(DesktopScreenGeometry.FileViewerLineFieldX, DesktopScreenGeometry.FileViewerLineFieldY),
            ScreenStepDto.Type("3"),
            ScreenStepDto.Click(DesktopScreenGeometry.FileViewerGoX, DesktopScreenGeometry.FileViewerLineFieldY, 1500)
        ]),
        DesktopScreen("history", "Desktop Git history",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.FileViewerCloseX, DesktopScreenGeometry.FileViewerCloseY, 1500),
            ScreenStepDto.Click(DesktopScreenGeometry.GitCommitMessageX, DesktopScreenGeometry.GitCommitButtonY, 3000),
            ScreenStepDto.Click(DesktopScreenGeometry.GitHistoryButtonX, DesktopScreenGeometry.GitHistoryButtonAfterCommitY, 2500)
        ]),
        DesktopScreen("capabilities", "Desktop capabilities",
        [
            ScreenStepDto.Click(DesktopScreenGeometry.GitHistoryBackX, DesktopScreenGeometry.GitHistoryBackY, 1500),
            ScreenStepDto.Click(DesktopScreenGeometry.CapabilityModulesButtonX, DesktopScreenGeometry.ChromeButtonY, 2000),
            ScreenStepDto.Click(DesktopScreenGeometry.CapabilityActionX, DesktopScreenGeometry.CapabilityCursorRowY, 2000)
        ]),
        Unavailable("diagnostics", "Desktop diagnostics"),
        Unavailable("metrics", "Desktop metrics"),
        Unavailable("validation", "Desktop validation", ValidationIsSidebar),
        Unavailable("database", "Desktop database")
    ];

    /// <summary>
    /// The command center on a phone, one New UI phone scene per screen, plus the connect page
    /// it signs in from. Members, applications and files open as sheets, so each route closes
    /// the sheet it opened by its grabber before the next one opens another.
    /// </summary>
    private static IReadOnlyList<ProductScreenDto> Mobile() =>
    [
        MobileScreen("sign-in", "Mobile sign-in",
        [
            ScreenStepDto.Fill(MobileScreenSurface.ConnectFieldLabel, DebugLayout.DemoServerUrl),
            ScreenStepDto.Settle(800)
        ]),
        MobileScreen("team", "Mobile team",
        [
            ScreenStepDto.Tap(DebugLayout.DemoServerName, 3500)
        ]),
        MobileScreen("tasks", "Mobile tasks",
        [
            ScreenStepDto.Tap("Tasks", 2500)
        ]),
        MobileScreen("repo", "Mobile repository",
        [
            ScreenStepDto.Tap(DemoRepository, 2500)
        ]),
        MobileScreen("settings", "Mobile settings",
        [
            ScreenStepDto.Tap(BackToRepositories, 1200),
            ScreenStepDto.Tap("Settings", 2000)
        ]),
        // A member opens over the team as a sheet; its overview is the Apps tab.
        MobileScreen("agent-overview", "Mobile member overview",
        [
            ScreenStepDto.Tap("Team", 1500),
            ScreenStepDto.Tap(DemoMember, 2500)
        ]),
        MobileScreen("application", "Mobile application",
        [
            ScreenStepDto.Tap("Open application Storefront", 4000)
        ]),
        MobileScreen("chat", "Mobile member chat",
        [
            ScreenStepDto.Tap(BackToApps, 1200),
            ScreenStepDto.Tap("Chat", 2000),
            ScreenStepDto.Fill(MessageTheAgent, FirstPrompt),
            ScreenStepDto.Tap("Send", 3000)
        ]),
        // The change list rests at a quarter of the page under the commit box; the route opens it
        // to select the agent's file, lets it back down, and writes the message.
        MobileScreen("agent-git", "Mobile member Git",
        [
            ScreenStepDto.Tap("Git", 2500),
            ScreenStepDto.Tap(ShowAllChanges, 900),
            ScreenStepDto.Tap($"Select {ProductGridPath}"),
            ScreenStepDto.Tap(ShowFewerChanges, 900),
            ScreenStepDto.Fill("Commit message", CommitMessage),
            ScreenStepDto.Settle(800)
        ]),
        MobileScreen("agent-files", "Mobile member Files",
        [
            ScreenStepDto.Tap("Files", 2500),
            ScreenStepDto.Tap("Expand apps", 1200),
            ScreenStepDto.Tap("Expand apps/storefront", 1200)
        ]),
        MobileScreen("agent-file", "Mobile file",
        [
            ScreenStepDto.Tap($"Open {ProductGridPath}", 2500)
        ]),
        MobileScreen("agent-settings", "Mobile member settings",
        [
            ScreenStepDto.Tap(BackToFiles, 1200),
            ScreenStepDto.Tap(MemberSettings, 2000)
        ])
    ];

    private static ScreenStepDto[] Prompt(string text) =>
    [
        ScreenStepDto.Click(DesktopScreenGeometry.AgentPromptX, DesktopScreenGeometry.AgentPromptY),
        ScreenStepDto.Type(text),
        ScreenStepDto.Click(DesktopScreenGeometry.AgentSendX, DesktopScreenGeometry.AgentPromptY, 3000)
    ];

    private static int AgentFileRow(int offset)
        => DesktopScreenGeometry.GitTreeRowY(DesktopScreenGeometry.GitTreeFirstAgentFileRow + offset);

    private static ProductScreenDto DesktopScreen(string view, string title, IReadOnlyList<ScreenStepDto> steps)
        => new()
        {
            Id = $"{ProductSurface.Desktop}-{view}",
            Surface = ProductSurface.Desktop,
            View = view,
            Title = title,
            Width = DebugLayout.DesktopScreenshotWidth,
            Height = DebugLayout.DesktopScreenshotHeight,
            Steps = steps
        };

    private static ProductScreenDto MobileScreen(string view, string title, IReadOnlyList<ScreenStepDto> steps)
        => new()
        {
            Id = $"{ProductSurface.Mobile}-{view}",
            Surface = ProductSurface.Mobile,
            View = view,
            Title = title,
            Width = DebugLayout.MobileScreenWidth,
            Height = DebugLayout.MobileScreenHeight,
            Steps = steps
        };

    private static ProductScreenDto Unavailable(string view, string title, string? reason = null)
        => DesktopScreen(view, title, []) with { Available = false, UnavailableReason = reason ?? DemoHidesTab };
}
