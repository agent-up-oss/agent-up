namespace AgentUp.Server.Features.Security.Models;

/// <summary>
/// Per-call choices a security researcher makes about a tool. Every field is optional; the
/// catalog supplies the same defaults the tool's description advertises, so an agent can call
/// any tool with just a workspace and a target.
/// </summary>
public sealed record SecurityRunOptions(
    string? Extensions = null,
    string? FormPath = null,
    string? UserField = null,
    string? PassField = null,
    string? FailureText = null,
    string? Username = null,
    bool Deep = false);
