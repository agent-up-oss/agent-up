using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Providers;

/// <param name="sandbox">Confines the agent to its member's permission set. Null only where a
/// caller composes the provider for a test of the protocol itself.</param>
/// <param name="shells">Builds the Nix shell a capability delivers its agent through.</param>
public sealed class AcpProcessProvider(
    AgentCommandProvider commands,
    ILogger<AcpProcessProvider> logger,
    IAgentSandbox? sandbox = null,
    TeamMemberGrants? grants = null,
    IAgentNixShell? shells = null) : IAgentProcessProvider
{
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly ConcurrentQueue<string> _stderr = new();
    private readonly SemaphoreSlim _writes = new(1, 1);
    private Process? _process;
    private Task? _reader;
    private Task? _errorReader;
    private readonly CancellationTokenSource _lifetime = new();
    private long _nextId;

    public event Func<string, JsonElement, Task>? Notification;
    public event Func<string, JsonElement, Task<JsonElement>>? Request;
    public event Action<string?>? Exited;

    /// <summary>
    /// Puts the shell's variables over the agent's. The shell starts from the agent's PATH, but
    /// not from a library path declared for the agent, so that one is kept behind the shell's.
    /// </summary>
    internal static void ApplyShell(Dictionary<string, string> agent, IReadOnlyDictionary<string, string> shell)
    {
        foreach (var pair in shell)
            agent[pair.Key] = pair.Key == "LD_LIBRARY_PATH" && agent.GetValueOrDefault(pair.Key) is { Length: > 0 } declared
                ? $"{pair.Value}{Path.PathSeparator}{declared}"
                : pair.Value;
    }

    public async Task StartAsync(
        string agent,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        CancellationToken cancellationToken)
    {
        if (_process is not null) throw new InvalidOperationException("The ACP process has already started.");
        var command = await commands.ResolveAsync(agent, cancellationToken)
            ?? throw new InvalidOperationException($"{agent} ACP executable is not installed or is not on PATH.");
        var agentEnvironment = new Dictionary<string, string>(environment, StringComparer.Ordinal);
        foreach (var pair in command.Environment ?? new Dictionary<string, string>()) agentEnvironment[pair.Key] = pair.Value;
        if (command.NixShell is { } shell && shells is not null)
        {
            var path = agentEnvironment.GetValueOrDefault("PATH") ?? Environment.GetEnvironmentVariable("PATH");
            ApplyShell(agentEnvironment, await shells.ResolveAsync(shell, path, cancellationToken));
        }
        var launch = sandbox is null
            ? new AgentSandboxLaunch(command.FileName, command.Arguments, agentEnvironment, workingDirectory)
            : sandbox.Prepare(command, agentEnvironment, workingDirectory, grants ?? TeamMemberGrants.Author);
        var start = new ProcessStartInfo(launch.FileName) {
            WorkingDirectory = launch.WorkingDirectory, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in launch.Arguments) start.ArgumentList.Add(argument);
        // A sandboxed agent's environment is complete: nothing of the Server's own is inherited.
        if (sandbox is not null) start.Environment.Clear();
        foreach (var pair in launch.Environment) start.Environment[pair.Key] = pair.Value;
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
            {
                process.Dispose();
                throw new InvalidOperationException($"Could not start {command.FileName}.");
            }
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            process.Dispose();
            throw new InvalidOperationException($"Could not start the configured ACP executable '{command.FileName}'.", exception);
        }
        _process = process;
        _reader = ReadLoopAsync(process, _lifetime.Token);
        _errorReader = ReadErrorsAsync(process, _lifetime.Token);
    }

    public async Task<JsonElement> CallAsync(string method, object? parameters, CancellationToken cancellationToken)
    {
        await EnsureRunningAsync(cancellationToken);
        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, completion)) throw new InvalidOperationException("Could not allocate an ACP request ID.");
        try {
            await WriteAsync(new { jsonrpc = "2.0", id, method, @params = parameters }, cancellationToken);
            return await completion.Task.WaitAsync(cancellationToken);
        }
        catch (IOException exception)
        {
            await DrainStderrAsync(cancellationToken);
            throw new InvalidOperationException(ExitError(_process), exception);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    public Task NotifyAsync(string method, object? parameters, CancellationToken cancellationToken) =>
        WriteAsync(new { jsonrpc = "2.0", method, @params = parameters }, cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        if (process is null || process.HasExited) return;
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try { await process.WaitForExitAsync(stop.Token); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested) {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(cancellationToken);
        }
    }

    private async Task EnsureRunningAsync(CancellationToken cancellationToken)
    {
        var process = _process ?? throw new InvalidOperationException("The ACP process is not running.");
        if (!process.HasExited)
            return;

        await DrainStderrAsync(cancellationToken);
        throw new InvalidOperationException(ExitError(process));
    }

    private async Task WriteAsync(object value, CancellationToken cancellationToken)
    {
        var process = _process ?? throw new InvalidOperationException("The ACP process is not running.");
        var line = JsonSerializer.Serialize(value);
        await _writes.WaitAsync(cancellationToken);
        try { await process.StandardInput.WriteLineAsync(line.AsMemory(), cancellationToken); await process.StandardInput.FlushAsync(cancellationToken); }
        finally { _writes.Release(); }
    }

    private async Task ReadLoopAsync(Process process, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
        {
            try { using var document = JsonDocument.Parse(line); await DispatchAsync(document.RootElement.Clone(), cancellationToken); }
            catch (JsonException exception) { logger.LogWarning(exception, "ACP agent emitted invalid JSON: {Line}", line); }
            catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException or FormatException or IOException)
            { logger.LogWarning(exception, "ACP agent emitted an unusable JSON-RPC message: {Line}", line); }
        }
        if (!cancellationToken.IsCancellationRequested)
        {
            await process.WaitForExitAsync(cancellationToken);
            await DrainStderrAsync(cancellationToken);
            HandleExit(process);
        }
    }

    /// <summary>
    /// A JSON-RPC error as the person reads it: the agent's own message, with the code kept at
    /// the end because sign-in detection matches on it. An error with no message stays raw.
    /// </summary>
    public static string ErrorText(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object
            || !error.TryGetProperty("message", out var message)
            || message.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(message.GetString()))
            return error.ToString();
        return error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number
            ? $"{message.GetString()} (ACP error {code.GetRawText()})"
            : message.GetString()!;
    }

    private async Task DispatchAsync(JsonElement message, CancellationToken cancellationToken)
    {
        if (message.TryGetProperty("id", out var idElement) && !message.TryGetProperty("method", out _))
        {
            var id = idElement.GetInt64();
            if (!_pending.TryGetValue(id, out var completion)) return;
            if (message.TryGetProperty("error", out var error)) completion.TrySetException(new InvalidOperationException(ErrorText(error)));
            else if (message.TryGetProperty("result", out var result)) completion.TrySetResult(result.Clone());
            else completion.TrySetException(new InvalidOperationException("The ACP agent returned a response without a result."));
            return;
        }
        if (!message.TryGetProperty("method", out var methodElement)) return;
        var method = methodElement.GetString() ?? "unknown";
        var parameters = message.TryGetProperty("params", out var value) ? value.Clone() : JsonSerializer.SerializeToElement(new { });
        if (message.TryGetProperty("id", out var requestId))
        {
            try {
                var result = Request is null ? JsonSerializer.SerializeToElement(new { }) : await Request(method, parameters);
                await WriteAsync(new { jsonrpc = "2.0", id = requestId.Clone(), result }, cancellationToken);
            } catch (Exception exception) when (exception is InvalidOperationException or IOException or OperationCanceledException) {
                await WriteAsync(new { jsonrpc = "2.0", id = requestId.Clone(), error = new { code = -32603, message = exception.Message } }, cancellationToken);
            }
        }
        else if (Notification is not null) await Notification(method, parameters);
    }

    private async Task ReadErrorsAsync(Process process, CancellationToken cancellationToken)
    {
        while (await process.StandardError.ReadLineAsync(cancellationToken) is { } line)
        {
            _stderr.Enqueue(line);
            TrimStderr();
        }
    }

    private void TrimStderr()
    {
        while (_stderr.Count > 12)
        {
            if (!_stderr.TryDequeue(out _))
                return;
        }
    }

    private async Task DrainStderrAsync(CancellationToken cancellationToken)
    {
        if (_errorReader is null)
            return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        using var drain = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try { await _errorReader.WaitAsync(drain.Token); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug("ACP stderr reader did not finish before the exit error was reported.");
        }
    }

    private void HandleExit(Process process)
    {
        var error = process.ExitCode == 0 ? null : ExitError(process);
        if (error is not null)
            logger.LogWarning("ACP process exited with a non-zero status.");
        foreach (var completion in _pending.Values) completion.TrySetException(new InvalidOperationException(error ?? "Agent process exited."));
        Exited?.Invoke(error);
    }

    private string ExitError(Process? process)
    {
        var code = process is { HasExited: true } ? process.ExitCode : -1;
        var lines = _stderr.ToArray();
        if (lines.Length == 0)
            return $"Agent process exited with code {code}.";
        var tail = lines.Length <= 12 ? lines : lines[^12..];
        return $"Agent process exited with code {code}: {string.Join(" ", tail.Select(line => line.Trim()).Where(line => line.Length > 0))}";
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        try { await StopAsync(CancellationToken.None); }
        catch (OperationCanceledException exception) { logger.LogDebug(exception, "ACP process stop was cancelled during disposal."); }
        if (_reader is not null) try { await _reader; } catch (OperationCanceledException exception) { logger.LogDebug(exception, "ACP reader was cancelled."); }
        if (_errorReader is not null) try { await _errorReader; } catch (OperationCanceledException exception) { logger.LogDebug(exception, "ACP error reader was cancelled."); }
        _process?.Dispose(); _writes.Dispose();
        _lifetime.Dispose();
    }
}
