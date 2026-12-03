namespace AgentUp.Browser.Streaming.Models;

/// <summary>
/// Whether a command may run in a session. A navigation approved because the workspace had an
/// egress proxy names that proxy; if the session that would run it was relaunched without it,
/// for example because the workspace's access changed while the command waited, it is refused
/// rather than loaded on an unfenced network.
/// </summary>
public static class BrowserProxyRequirement
{
    public static string? Refusal(BrowserCommandDto command, string? sessionProxy) =>
        command.RequiredProxy is null || string.Equals(command.RequiredProxy, sessionProxy, StringComparison.Ordinal)
            ? null
            : "Browser navigation blocked: this workspace's external access changed before the navigation ran.";
}
