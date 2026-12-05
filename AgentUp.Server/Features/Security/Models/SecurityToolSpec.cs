namespace AgentUp.Server.Features.Security.Models;

/// <summary>
/// One Kali tool the Server can run: the allowlisted executable name and what a call to it
/// needs beyond the validated target. <see cref="SecurityToolCatalog"/> owns the closed set;
/// a tool outside it has no executable and cannot be started.
/// </summary>
public sealed record SecurityToolSpec(
    string Id,
    string Command,
    string Description,
    TimeSpan Timeout,
    string? WordlistKind = null);
