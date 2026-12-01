using System.Text.RegularExpressions;

namespace AgentUp.Server.Features.Agents.Models;

/// <summary>
/// How a merged pull request names the ticket it closed, so the epic manager can find the epic
/// that ticket belonged to. Merging stays with the host; this only reads what the pull already said.
/// </summary>
public static partial class MergedPullEpicLink
{
    public static int? ClosedTicketNumber(string? body, string? headRef)
    {
        if (!string.IsNullOrWhiteSpace(headRef))
        {
            var branch = BranchTicket().Match(headRef.Trim());
            if (branch.Success)
                return int.Parse(branch.Groups[1].Value);
        }

        if (string.IsNullOrWhiteSpace(body))
            return null;
        var close = ClosingTicket().Match(body);
        return close.Success ? int.Parse(close.Groups[1].Value) : null;
    }

    [GeneratedRegex(@"agent-up/issue-(\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BranchTicket();

    [GeneratedRegex(@"(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\s+#(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClosingTicket();
}
