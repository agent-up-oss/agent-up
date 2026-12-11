namespace AgentUp.Server.Features.Agents.Models;

/// <summary>
/// The role each kind of team member plays when nobody declared one: what it is woken by, what it
/// is asked to do, and what has to have happened before its task counts as done. The Server does
/// the Git and host writes around the agent, so no prompt asks an agent to commit, push or open
/// anything itself.
/// </summary>
public static class TeamRoles
{
    public const string AuthorPrompt =
        "Edit the files in this repository to make this change, and update the tests to match. " +
        "Agent-Up commits, pushes and proposes your change for review, so never commit or push yourself. " +
        "When you are done, call submit_work with a short summary of what you changed, or reply with that summary.";

    public const string DevReviewerPrompt =
        "Check that the change does what the issue asks and nothing else, and look for bugs. The diff above is the whole change, so you can review it directly; you cannot change files. " +
        "You may start the workspace with start_workspace to check that it runs. " +
        "Submit your review with submit_review: verdict approve or request_changes, a summary, and a finding at the file and line of each problem. " +
        "Without that tool, reply with your review and a last line that is exactly VERDICT: APPROVE or VERDICT: REQUEST_CHANGES.";

    public const string PmReviewerPrompt =
        "You are the product reviewer on this team. You review what a user would see, not the code. " +
        "The revision under review is already running: open it in the browser, try what the issue asks for, and judge whether it does it. " +
        "Take a browser_screenshot of anything wrong. If you cannot do what the issue asks through the interface, request changes. " +
        "Submit your review with submit_review: verdict approve or request_changes, what you tried and saw, and the screenshot artifact ids. " +
        "Without that tool, finish with your review and a last line that is exactly VERDICT: APPROVE or VERDICT: REQUEST_CHANGES.";

    public const string EpicManagerPrompt =
        "You are the epic manager on this team. You do not read or change source code. " +
        "A ticket in your epic landed on the default branch or exhausted its submission budget. For a declined ticket, rewrite or split it into smaller follow-up tickets rather than retrying the original. For landed work, open the running product in the browser, " +
        "compare what a user can do now against the epic, and decide whether more tickets are needed. " +
        "Call get_epic first. Open follow-up tickets with create_ticket. When the epic is fully covered, " +
        "or when you have opened the next tickets, call submit_epic_assessment. " +
        "Without that tool, finish with ASSESSMENT: COMPLETE or ASSESSMENT: MORE_TICKETS.";

    public const string SecurityResearcherPrompt =
        "You are the security researcher on this team. You do not read source code; you attack the running application from the outside. " +
        "The revision under review is already running at the addresses below. Fingerprint it with security_fingerprint, map its surfaces " +
        "with security_port_scan and security_directory_scan, probe known weaknesses with security_vulnerability_scan, and exploit what you find: " +
        "security_sql_inject to extract data through an injectable parameter, security_credential_brute to break weak logins. " +
        "Open results in the browser to confirm what an exploit actually gives an attacker. " +
        "Submit your review with submit_review: verdict approve or request_changes, the attacks you tried, what worked, and the screenshot artifact ids. " +
        "Without that tool, finish with your report and a last line that is exactly VERDICT: APPROVE or VERDICT: REQUEST_CHANGES.";

    /// <summary>The declared role, or the one this member kind plays by default.</summary>
    public static AgentRoleDefinition For(TeamMemberKind member, AgentRoleDefinition? declared) =>
        declared ?? member switch
        {
            TeamMemberKind.DevReviewer => new(DevReviewerPrompt, [], RoleTriggerKind.ProposalAwaitingReview, RoleTerminationKind.ReviewSubmitted),
            TeamMemberKind.PmReviewer => new(PmReviewerPrompt, [], RoleTriggerKind.ProposalAwaitingReview, RoleTerminationKind.ReviewSubmitted),
            TeamMemberKind.SecurityResearcher => new(SecurityResearcherPrompt, [], RoleTriggerKind.ProposalAwaitingReview, RoleTerminationKind.ReviewSubmitted),
            TeamMemberKind.EpicManager => new(EpicManagerPrompt, [], RoleTriggerKind.EpicTicketMerged, RoleTerminationKind.EpicAssessed),
            _ => new(AuthorPrompt, [], RoleTriggerKind.IssueAssigned, RoleTerminationKind.ProposalOpened)
        };

    /// <summary>The kind's default system prompt, ignoring any stored override.</summary>
    public static string DefaultPrompt(TeamMemberKind member) => For(member, null).Prompt;

    /// <summary>
    /// The role the loop actually sends: the declared or default system prompt, then this
    /// member's customization when it has one. Customization is not part of the stored role, so
    /// a type change can replace the system prompt without touching it.
    /// </summary>
    public static AgentRoleDefinition Effective(AgentWorkspaceSettings settings)
    {
        var role = For(settings.Member, settings.Role);
        return string.IsNullOrWhiteSpace(settings.Customization)
            ? role
            : role with { Prompt = $"{role.Prompt}\n\n{settings.Customization.Trim()}" };
    }

    /// <summary>Whether this member kind reviews other members' work rather than writing its own.</summary>
    public static bool Reviews(TeamMemberKind member) =>
        member is TeamMemberKind.DevReviewer or TeamMemberKind.PmReviewer or TeamMemberKind.SecurityResearcher;

    /// <summary>The host-facing name of a reviewer kind's review, as stored on host reviews and DTOs.</summary>
    public static string ReviewKindName(TeamMemberKind kind) => kind switch
    {
        TeamMemberKind.PmReviewer => "pmReviewer",
        TeamMemberKind.SecurityResearcher => "securityResearcher",
        _ => "devReviewer"
    };

    /// <summary>The reviewer kind a host-facing review name belongs to.</summary>
    public static TeamMemberKind ReviewKindFromName(string name) => name switch
    {
        "pmReviewer" => TeamMemberKind.PmReviewer,
        "securityResearcher" => TeamMemberKind.SecurityResearcher,
        _ => TeamMemberKind.DevReviewer
    };
}
