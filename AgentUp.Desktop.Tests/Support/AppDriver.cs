using AgentUp.Desktop.Features.Files.Providers;
using AgentUp.Desktop.Features.Console.Providers;
using AgentUp.Desktop.Features.Workspaces.DTOs;
using AgentUp.Desktop.Features.Agents.Providers;
using AgentUp.Desktop.Features.Git.Providers;
using AgentUp.Desktop.Features.Validation.Providers;
using AgentUp.Desktop.Features.Workspaces.Providers;
using AgentUp.Desktop.Composition;
using AgentUp.Desktop.Features.Workspaces.Views;
using Avalonia.Controls;

namespace AgentUp.Desktop.Tests.Support;

internal sealed class AppDriver
{
    private static readonly List<MainWindow> OpenWindows = [];
    private readonly MainWindow _window;

    internal static void CloseWindows()
    {
        foreach (var window in OpenWindows)
            window.Close();
        OpenWindows.Clear();
    }

    public SidebarDriver Sidebar { get; }
    public ContentDriver Content { get; }

    internal MainWindow Window => _window;

    private AppDriver(MainWindow window)
    {
        _window = window;
        Sidebar = new SidebarDriver(window);
        Content = new ContentDriver(window);
    }

    public static async Task<AppDriver> LaunchEmptyAsync()
        => await LaunchAsync([]);

    public static async Task<AppDriver> LaunchWithWorkspaceAsync(WorkspaceDto workspace)
        => await LaunchAsync([workspace]);

    public static async Task<AppDriver> LaunchWithWorkspaceAsync(
        WorkspaceDto workspace,
        Func<NativeWebView> webViewFactory)
        => await LaunchAsync([workspace], webViewFactory);

    public static async Task<AppDriver> LaunchWithWorkspacesAsync(List<WorkspaceDto> workspaces)
        => await LaunchAsync(workspaces);

    public static async Task<AppDriver> LaunchWithWorkspacesAsync(
        List<WorkspaceDto> workspaces,
        Func<NativeWebView> webViewFactory)
        => await LaunchAsync(workspaces, webViewFactory);

    public static async Task<AppDriver> LaunchWithServerErrorAsync()
    {
        var handler = new ErrorHttpMessageHandler();
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var workspaceClient = new WorkspaceApiClient(http);
        var consoleClient = new ConsoleApiClient(http);
        return await LaunchWithClientsAsync(
            workspaceClient,
            consoleClient,
            new GitApiClient(http),
            new ValidationFlowApiClient(http),
            new AgentApiClient(http),
            serverHttp: http);
    }

    public static async Task<(AppDriver Driver, MutableFakeHttpMessageHandler Handler)> LaunchWithMutableWorkspacesAsync(
        List<WorkspaceDto> initial,
        Func<NativeWebView>? webViewFactory = null)
    {
        var handler = new MutableFakeHttpMessageHandler(initial);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var workspaceClient = new WorkspaceApiClient(http);
        var consoleClient = new ConsoleApiClient(http);
        var driver = await LaunchWithClientsAsync(
            workspaceClient,
            consoleClient,
            new GitApiClient(http),
            new ValidationFlowApiClient(http),
            new AgentApiClient(http),
            webViewFactory,
            serverHttp: http);
        return (driver, handler);
    }

    public static async Task<AppDriver> LaunchWithWorkspacesAndOutputAsync(
        List<WorkspaceDto> workspaces,
        Dictionary<string, List<string>> outputLines,
        Func<NativeWebView>? webViewFactory = null)
    {
        var handler = new FakeHttpMessageHandler(workspaces, outputLines);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var workspaceClient = new WorkspaceApiClient(http);
        var consoleClient = new ConsoleApiClient(http);
        return await LaunchWithClientsAsync(
            workspaceClient,
            consoleClient,
            new GitApiClient(http),
            new ValidationFlowApiClient(http),
            new AgentApiClient(http),
            webViewFactory,
            serverHttp: http);
    }

    public static async Task<(AppDriver Driver, FakeHttpMessageHandler Handler)> LaunchWithFakeHttpAsync(
        WorkspaceDto workspace,
        Func<NativeWebView>? webViewFactory = null,
        Uri? serverUri = null,
        Action<FakeHttpMessageHandler>? configure = null)
    {
        var handler = new FakeHttpMessageHandler([workspace]);
        configure?.Invoke(handler);
        var driver = await LaunchAsync([workspace], webViewFactory, handler, serverUri);
        return (driver, handler);
    }

    private static async Task<AppDriver> LaunchAsync(
        List<WorkspaceDto> workspaces,
        Func<NativeWebView>? webViewFactory = null,
        FakeHttpMessageHandler? handler = null,
        Uri? serverUri = null)
    {
        handler ??= new FakeHttpMessageHandler(workspaces);
        var http = new HttpClient(handler) { BaseAddress = serverUri ?? new Uri("http://localhost:5000") };
        var workspaceClient = new WorkspaceApiClient(http);
        var consoleClient = new ConsoleApiClient(http);
        return await LaunchWithClientsAsync(
            workspaceClient,
            consoleClient,
            new GitApiClient(http),
            new ValidationFlowApiClient(http),
            new AgentApiClient(http),
            webViewFactory,
            http);
    }

    private static async Task<AppDriver> LaunchWithClientsAsync(
        WorkspaceApiClient workspaceClient,
        ConsoleApiClient consoleClient,
        GitApiClient gitClient,
        ValidationFlowApiClient validationClient,
        AgentApiClient agentClient,
        Func<NativeWebView>? webViewFactory = null,
        HttpClient? serverHttp = null)
    {
        var vm = MainViewModelFactory.Create(
            workspaceClient,
            consoleClient,
            gitClient: gitClient,
            filesClient: new WorkspaceFilesApiClient(serverHttp ?? new HttpClient(new FakeHttpMessageHandler([])) { BaseAddress = new Uri("http://localhost:5000") }),
            validationClient: validationClient,
            agentClient: agentClient,
            entitlementsHttp: serverHttp,
            commandCenter: InterfaceTestComposition.Classic());
        var window = serverHttp is null
            ? new MainWindow { DataContext = vm }
            : new MainWindow(serverHttp) { DataContext = vm };
        window.WebViewFactory = webViewFactory
            ?? (() => throw new InvalidOperationException("WebView not available in headless tests"));
        OpenWindows.Add(window);
        window.Show();

        await vm.InitializeAsync();
        await HeadlessExtensions.FlushAsync();

        return new AppDriver(window);
    }
}
