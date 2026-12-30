using System.ComponentModel.DataAnnotations;

namespace AgentUp.Server.Features.Agents.DTOs;

public sealed record CoordinationRequest([Required, MaxLength(4000)] string Goal);
public sealed record Assignment(string WorkspaceId, string Task);
public sealed record CoordinationStep(string WorkspaceId, string Name, string Task, string? Reply = null);
public sealed record Coordination(Guid Id, string Goal, string Phase, CoordinationStep[] Steps, string? Detail = null);
