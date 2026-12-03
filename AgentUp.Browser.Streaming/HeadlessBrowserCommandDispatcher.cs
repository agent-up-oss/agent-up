using System.Collections.Concurrent;
using AgentUp.Browser.Streaming.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PuppeteerSharp;

namespace AgentUp.Browser.Streaming;

public sealed class HeadlessBrowserCommandDispatcher(
    BrowserSessionStore store,
    HeadlessBrowserSessionManager sessionManager,
    CdpBrowserExecutor executor,
    ILogger<HeadlessBrowserCommandDispatcher> logger)
    : IHostedService
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _workspaceLocks = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private int _stopCalled;

    public Task StartAsync(CancellationToken ct)
    {
        _cts = new CancellationTokenSource();
        Interlocked.Exchange(ref _stopCalled, 0);
        _loop = RunAsync(_cts.Token);
        return Task.CompletedTask;
    }

    // Shutdown paths can stop a hosted service more than once (WebApplicationFactory
    // disposal does), so this has to be idempotent: cancelling an already-disposed
    // source throws ObjectDisposedException and fails the whole host shutdown.
    public async Task StopAsync(CancellationToken ct)
    {
        if (_cts is null) return;
        if (Interlocked.Exchange(ref _stopCalled, 1) != 0) return;
        await _cts.CancelAsync();
        if (_loop is not null)
            try { await _loop.WaitAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var ids = store.WorkspaceIds.ToList();
            if (ids.Count == 0)
            {
                await DelayAsync(200, ct);
                continue;
            }

            BrowserCommandDto? command;
            try
            {
                command = await store.TryDequeueAsync(ids, TimeSpan.FromMilliseconds(500), ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (command is null) continue;

            _ = Task.Run(() => ExecuteAndCompleteAsync(command, ct));
        }
    }

    private async Task ExecuteAndCompleteAsync(BrowserCommandDto command, CancellationToken ct)
    {
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(
            ct,
            store.SupersessionToken(command));
        var executionToken = execution.Token;
        var gate = _workspaceLocks.GetOrAdd(command.WorkspaceId, _ => new SemaphoreSlim(1, 1));
        try { await gate.WaitAsync(executionToken); }
        catch (OperationCanceledException)
        {
            store.CompleteCommand(Fail(command, ct.IsCancellationRequested
                ? "Browser command was cancelled during shutdown."
                : "Browser navigation was superseded by a newer request."));
            return;
        }

        BrowserCommandResultDto result;
        try
        {
            var session = command.Kind == BrowserCommandKind.Navigate
                ? await sessionManager.EnsureSessionAsync(command.WorkspaceId, executionToken)
                : sessionManager.GetSession(command.WorkspaceId);

            result = session is null
                ? Fail(command, $"No browser session for workspace '{command.WorkspaceId}'. Navigate to a URL first.")
                : BrowserProxyRequirement.Refusal(command, session.ProxyServer) is { } refusal
                    ? Fail(command, refusal)
                    : await executor.ExecuteAsync(session, command, executionToken);
        }
        catch (OperationCanceledException) when (executionToken.IsCancellationRequested)
        {
            result = Fail(command, ct.IsCancellationRequested
                ? "Browser command was cancelled during shutdown."
                : "Browser navigation was superseded by a newer request.");
        }
        catch (Exception ex) when (ex is PuppeteerException or ProcessException or InvalidOperationException or IOException or TimeoutException)
        {
            logger.LogError(ex, "Error executing browser command {CommandId}.", command.CommandId);
            result = Fail(command, "Browser command execution failed.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Unexpected error executing browser command {CommandId}.", command.CommandId);
            result = Fail(command, "Browser command execution failed.");
        }
        finally
        {
            gate.Release();
        }

        store.CompleteCommand(result);
    }

    private static BrowserCommandResultDto Fail(BrowserCommandDto command, string error) =>
        new(command.CommandId, false, null, error);

    private static async Task DelayAsync(int ms, CancellationToken ct)
    {
        try { await Task.Delay(ms, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
    }
}
