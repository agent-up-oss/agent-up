namespace AgentUp.Server.Features.Security.DTOs;

/// <summary>
/// One security tool run, as an MCP caller sees it: the tool, the validated target, the exit
/// state, and the captured output. A tool that is not installed says so in <see cref="Error"/>
/// with the remedy, distinct from a run that started and found nothing.
/// </summary>
public sealed record SecurityToolResultDto(
    string Tool,
    string Target,
    bool Ok,
    int? ExitCode,
    bool TimedOut,
    bool Truncated,
    string Output,
    string? Error = null);
