namespace AgentUp.Capabilities.Abstractions.Features.Capabilities.Models;

/// <param name="NixShell">The generated <c>default.nix</c> whose environment the command needs, when Nix delivers it.</param>
public sealed record CapabilityLaunchPlan(
    string Command,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string>? Environment = null,
    IReadOnlyList<string>? Arguments = null,
    string? NixShell = null);
