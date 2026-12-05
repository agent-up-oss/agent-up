using AgentUp.Server.Features.Security.DTOs;
using AgentUp.Server.Features.Security.Interfaces;
using AgentUp.Server.Features.Security.Models;
using AgentUp.Server.Features.Security.Providers;
using Microsoft.Extensions.Logging;

namespace AgentUp.Server.Features.Security.Services;

/// <summary>
/// Runs one Kali-backed security tool against an application the Server hosts. Every call takes
/// the same shape: validate the target against the workspace's allocated range, materialize any
/// wordlist into the scratch directory, build arguments from the closed command allowlist, and
/// execute through the sandbox. Nothing here shells out, and no caller-supplied string ever
/// names an executable.
/// </summary>
public sealed class SecurityToolService(
    WorkspaceTargetProvider targets,
    SecurityToolCatalog catalog,
    SecurityWordlists wordlists,
    ISecurityToolRunner runner,
    ILogger<SecurityToolService> logger)
{
    public async Task<SecurityToolResultDto> RunAsync(
        string workspaceId,
        string toolId,
        string targetUrl,
        SecurityRunOptions options,
        CancellationToken cancellationToken)
    {
        var spec = SecurityToolCatalog.Find(toolId);
        if (spec is null)
            return Refused(toolId, targetUrl,
                $"Unknown security tool '{toolId}'. Available: {string.Join(", ", SecurityToolCatalog.All.Select(tool => tool.Id).OrderBy(id => id, StringComparer.Ordinal))}.");

        SecurityToolOutcome outcome;
        try
        {
            var resolution = await targets.ResolveAsync(workspaceId, targetUrl, cancellationToken);
            if (!resolution.Ok)
                return Refused(toolId, targetUrl ?? "", resolution.Error ?? "The target could not be validated.");

            var resolved = await EnsureWordlistsAsync(workspaceId, spec, cancellationToken);
            var invocation = catalog.Build(toolId, resolution.Target!, resolution.Range!, options, resolved);
            logger.LogInformation("Running security tool {Tool} ({Command}) against {Target} for workspace {Workspace}",
                toolId, spec.Command, resolution.Target!.BaseUrl, workspaceId);
            outcome = await runner.RunAsync(invocation, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            return Refused(toolId, targetUrl ?? "", exception.Message);
        }

        return new SecurityToolResultDto(
            outcome.Tool, outcome.Target, outcome.Ok, outcome.ExitCode, outcome.TimedOut,
            outcome.Truncated, outcome.Output, outcome.Error);
    }

    private async Task<IReadOnlyDictionary<string, string>> EnsureWordlistsAsync(
        string workspaceId,
        SecurityToolSpec spec,
        CancellationToken cancellationToken)
    {
        var kinds = new List<string>();
        if (spec.WordlistKind is { } kind)
            kinds.Add(kind);
        if (spec.Id == "security_credential_brute")
        {
            kinds.Add(SecurityWordlists.UserList);
            kinds.Add(SecurityWordlists.PasswordList);
        }

        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var wordlistKind in kinds.Distinct(StringComparer.Ordinal))
            resolved[wordlistKind] = await wordlists.EnsureAsync(workspaceId, wordlistKind, cancellationToken);
        return resolved;
    }

    private static SecurityToolResultDto Refused(string toolId, string target, string error) =>
        new(toolId, target, false, null, false, false, "", error);
}
