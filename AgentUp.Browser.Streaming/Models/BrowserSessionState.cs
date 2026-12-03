using PuppeteerSharp;

namespace AgentUp.Browser.Streaming.Models;

public sealed class BrowserSessionState
{
    private readonly Dictionary<string, IPage> _pagesByOrigin = new(StringComparer.Ordinal);

    public BrowserSessionState(string workspaceId, IBrowser browser, IPage page)
    {
        WorkspaceId = workspaceId;
        Browser = browser;
        Page = page;
    }

    public string WorkspaceId { get; }
    public IBrowser Browser { get; }
    public IPage Page { get; private set; }

    /// <summary>The egress proxy this browser was launched behind, or null for the default network.</summary>
    public string? ProxyServer { get; init; }

    /// <summary>
    /// Cursor-change tracking for this session's viewers. Per-session rather than shared,
    /// so it cannot outlive the session and suppress the next one's first frame.
    /// </summary>
    public CursorBroadcastTracker Cursors { get; } = new();

    public string CurrentUrl => Page.Url;

    private static readonly NavigationOptions NavOptions = new() { Timeout = 30000 };

    public async Task<IPage> ActivatePageForUrlAsync(Uri uri, CancellationToken ct)
    {
        var pageKey = PageKeyForUrl(uri);
        if (_pagesByOrigin.TryGetValue(pageKey, out var cached) && !cached.IsClosed)
        {
            Page = cached;
            await Page.BringToFrontAsync().WaitAsync(ct);
            return cached;
        }

        var page = Page.Url == "about:blank" && !_pagesByOrigin.ContainsValue(Page)
            ? Page
            : await Browser.NewPageAsync().WaitAsync(ct);
        _pagesByOrigin[pageKey] = page;
        Page = page;
        await Page.BringToFrontAsync().WaitAsync(ct);
        return page;
    }

    public async Task SetViewportAsync(ViewPortOptions viewport, CancellationToken ct)
    {
        var pages = _pagesByOrigin.Values
            .Append(Page)
            .Distinct()
            .Where(page => !page.IsClosed)
            .ToArray();

        foreach (var page in pages)
            await page.SetViewportAsync(viewport).WaitAsync(ct);
    }

    public Task GoBackAsync(CancellationToken ct) => Page.GoBackAsync(NavOptions).WaitAsync(ct);
    public Task GoForwardAsync(CancellationToken ct) => Page.GoForwardAsync(NavOptions).WaitAsync(ct);
    public Task ReloadAsync(CancellationToken ct) => Page.ReloadAsync(timeout: 30000).WaitAsync(ct);

    public static string PageKeyForUrl(Uri uri)
        => uri.GetLeftPart(UriPartial.Authority);
}
