namespace AgentUp.Server.Features.Agents.Models;

/// <summary>One epic that needs an assessment because a ticket in it just merged.</summary>
public sealed record EpicWorkItem(
    string Id,
    string ModuleId,
    string Owner,
    string Repository,
    int EpicNumber,
    string Title,
    string Body,
    string Url,
    int MergedPullNumber,
    string? HeldByWorkspaceId = null,
    string Outcome = "merged",
    string? SourceOrigin = null);

/// <summary>An assessment already recorded, so the same merged pull does not wake the manager again.</summary>
public sealed record EpicAssessmentReceipt(
    string Owner,
    string Repository,
    int EpicNumber,
    int MergedPullNumber,
    DateTimeOffset AssessedAt,
    string Outcome = "merged",
    string? ModuleId = null,
    string? SourceOrigin = null);
