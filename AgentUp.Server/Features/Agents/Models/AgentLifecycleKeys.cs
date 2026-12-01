namespace AgentUp.Server.Features.Agents.Models;

/// <summary>
/// The ACP session identity that outlives one loop attempt. Authors keep one session per ticket,
/// reviewers one per proposal, and an epic manager one per epic, so a later activation of the
/// same work resumes rather than starting a blank conversation.
/// </summary>
public static class AgentLifecycleKeys
{
    public static string Ticket(string owner, string repository, int number) =>
        $"ticket:{owner}/{repository}#{number}";

    public static string Proposal(string owner, string repository, string number) =>
        $"proposal:{owner}/{repository}#{number}";

    public static string Epic(string owner, string repository, int number) =>
        $"epic:{owner}/{repository}#{number}";

    /// <summary>
    /// The epic named by a lifecycle key or an epic-queue id. Both <c>epic:owner/repo#n</c> and
    /// <c>epic:owner/repo#n:pr:m</c> name the same epic.
    /// </summary>
    public static (string Owner, string Repository, int Number)? ParseEpic(string id)
    {
        if (!id.StartsWith("epic:", StringComparison.Ordinal))
            return null;
        var value = id["epic:".Length..];
        var hash = value.IndexOf('#');
        if (hash <= 0)
            return null;
        var path = value[..hash];
        var rest = value[(hash + 1)..];
        var colon = rest.IndexOf(':');
        var numberText = colon < 0 ? rest : rest[..colon];
        var slash = path.IndexOf('/');
        if (slash <= 0 || !int.TryParse(numberText, out var number))
            return null;
        return (path[..slash], path[(slash + 1)..], number);
    }
}
