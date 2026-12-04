namespace AgentUp.Server.Features.Security.Models;

/// <summary>
/// One prepared Kali tool run. <paramref name="Command"/> is always a name from the closed
/// allowlist in <see cref="SecurityToolCatalog.Commands"/> — never a caller-supplied executable
/// path — so nothing but the packaged tools can reach <c>ProcessStartInfo</c>.
/// </summary>
public sealed record SecurityToolInvocation(
    string Tool,
    string Command,
    IReadOnlyList<string> Arguments,
    TimeSpan Timeout,
    string Target = "");
