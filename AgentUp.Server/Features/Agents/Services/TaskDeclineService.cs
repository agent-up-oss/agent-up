using AgentUp.Server.Features.Forge.Controllers;
using AgentUp.Server.Features.Agents.Models;
using Microsoft.Extensions.Logging;

namespace AgentUp.Server.Features.Agents.Services;

/// <summary>Retries host closure of terminal tasks without putting them back into author work.</summary>
public sealed class TaskDeclineService(TaskQueueService queue, ForgeController forge, ILogger<TaskDeclineService>? logger = null)
{
    public async Task ReconcileAsync(string workspaceId, CancellationToken cancellationToken)
    {
        var repository = forge.ResolveRepository(workspaceId);
        if (repository is null) return;
        foreach (var task in queue.Declined().Where(task => (task.HeldByWorkspaceId is null || task.HeldByWorkspaceId == workspaceId)
            && task.Owner.Equals(repository.Owner, StringComparison.OrdinalIgnoreCase)
            && task.Repository.Equals(repository.Repository, StringComparison.OrdinalIgnoreCase)
            && TaskSourceHost.Matches(task, repository.ModuleId ?? "", repository.Origin)
            && !task.DeclineClosed && task.Proposal is not null))
        {
            try
            {
                if (await forge.CloseProposalAsync(workspaceId, task.Proposal!.Number, cancellationToken))
                    queue.ConfirmDeclined(task.Owner, task.Repository, task.Id);
            }
            catch (Exception exception) when (exception is HttpRequestException or NotSupportedException
                || exception is TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger?.LogWarning(exception, "The host could not close a declined proposal; closure remains pending.");
            }
        }
    }
}
