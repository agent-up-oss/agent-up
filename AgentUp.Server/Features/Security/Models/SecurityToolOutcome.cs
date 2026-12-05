namespace AgentUp.Server.Features.Security.Models;

/// <summary>
/// What one tool run produced. A run that never started (missing tool, refused sandbox) is
/// <see cref="Started"/> false with a reason, so the caller distinguishes "not installed"
/// from "exploit failed" instead of reading it out of an exit code.
/// </summary>
public sealed record SecurityToolOutcome(
    string Tool,
    string Target,
    bool Started,
    int? ExitCode,
    bool TimedOut,
    string Output,
    bool Truncated,
    string? Error)
{
    public bool Ok => Started && ExitCode == 0 && !TimedOut;

    public static SecurityToolOutcome NotStarted(string tool, string target, string error) =>
        new(tool, target, false, null, false, "", false, error);
}
