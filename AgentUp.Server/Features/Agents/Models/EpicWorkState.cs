namespace AgentUp.Server.Features.Agents.Models;

/// <summary>On-disk envelope for the epic work queue and its assessment receipts.</summary>
public sealed record EpicWorkState(
    List<EpicWorkItem> Items,
    List<EpicAssessmentReceipt> Receipts);
