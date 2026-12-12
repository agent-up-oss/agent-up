namespace AgentUp.Server.Features.Agents.Models;

/// <summary>Public host identity, independent of owner/repository names and credentials.</summary>
public static class TaskSourceHost
{
    public static string? Origin(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme is "https" or "http" ? uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped).ToLowerInvariant() : null;

    public static bool Matches(QueuedTask task, string moduleId, string? endpoint) =>
        (task.SourceModuleId is null || task.SourceModuleId.Equals(moduleId, StringComparison.OrdinalIgnoreCase))
        && Origin(endpoint) is { } origin
        && string.Equals(task.SourceOrigin ?? Origin(task.Url), origin, StringComparison.OrdinalIgnoreCase);
}
