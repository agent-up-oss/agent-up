namespace AgentUp.Browser.Streaming.Models;

/// <param name="RequiredProxy">
/// The egress proxy a navigation was approved under. The command only runs in a session that
/// still uses that proxy, so an approval cannot outlive the access it was granted for.
/// </param>
public sealed record BrowserCommandDto(
    Guid CommandId,
    string WorkspaceId,
    BrowserCommandKind Kind,
    string? Url,
    string? Selector,
    string? Text,
    string? Key,
    int TimeoutMs,
    bool ReloadIfSameUrl = true,
    string? RequiredProxy = null);
