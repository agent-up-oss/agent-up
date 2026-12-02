using AgentUp.Desktop.Features.Workspaces.Controllers;
using AgentUp.Desktop.Features.Workspaces.DTOs;
using AgentUp.Desktop.Features.Workspaces.Interfaces;
using AgentUp.Desktop.Features.Workspaces.Services;
using AgentUp.Desktop.Features.Workspaces.ViewModels;
using AgentUp.Desktop.Shared.Models;

namespace AgentUp.Desktop.Tests.Features.Workspaces.Unit;

[TestFixture]
public sealed class WorkspaceOverviewViewModelTests
{
    [Test]
    public void FormatBytes_usesTheSmallestReadableUnit()
    {
        Assert.That(WorkspaceOverviewViewModel.FormatBytes(512), Is.EqualTo("512 B"));
        Assert.That(WorkspaceOverviewViewModel.FormatBytes(2048), Is.EqualTo("2 KB"));
        Assert.That(WorkspaceOverviewViewModel.FormatBytes(5 * 1024 * 1024), Is.EqualTo("5 MB"));
    }

    [Test]
    public async Task LoadAsync_formatsServerOverviewMetrics()
    {
        var view = new WorkspaceOverviewViewModel(new WorkspacesController(new WorkspaceListService(new OverviewApiFake())));

        await view.LoadAsync("ws-1");

        Assert.Multiple(() =>
        {
            Assert.That(view.DisplayName, Is.EqualTo("Agent Up"));
            Assert.That(view.State, Is.EqualTo("Running"));
            Assert.That(view.Cpu, Is.EqualTo("12.5%"));
            Assert.That(view.Memory, Is.EqualTo("2 KB"));
            Assert.That(view.Storage, Is.EqualTo("5 MB"));
            Assert.That(view.ProcessCount, Is.EqualTo("3"));
            Assert.That(view.ApplicationCount, Is.EqualTo("4"));
            Assert.That(view.Commit, Is.EqualTo("abcdef12"));
            Assert.That(view.Branch, Is.EqualTo("main"));
            Assert.That(view.StateColor, Is.EqualTo(AgentUpThemeColors.StatusHealthy));
        });
    }

    [Test]
    public async Task LoadAsync_showsASkeletonAndClearsPreviousWorkspace_untilTheNextResponseArrives()
    {
        var hang = new TaskCompletionSource<WorkspaceOverviewDto?>();
        var fake = new OverviewApiFake();
        var view = new WorkspaceOverviewViewModel(new WorkspacesController(new WorkspaceListService(fake)));
        await view.LoadAsync("ws-1");
        fake.NextOverview = hang.Task;

        var pending = view.LoadAsync("ws-2");

        Assert.Multiple(() =>
        {
            Assert.That(view.ShowSkeleton, Is.True);
            Assert.That(view.DisplayName, Is.Empty);
            Assert.That(view.Cpu, Is.EqualTo("—"));
        });

        hang.SetResult(new WorkspaceOverviewDto(
            "ws-2",
            "Other",
            "/other",
            "/other",
            "topic",
            "ffffffffffff",
            "Stopped",
            1,
            1024,
            2048,
            1,
            2));
        await pending;

        Assert.Multiple(() =>
        {
            Assert.That(view.ShowSkeleton, Is.False);
            Assert.That(view.DisplayName, Is.EqualTo("Other"));
            Assert.That(view.Cpu, Is.EqualTo("1.0%"));
            Assert.That(view.StateColor, Is.EqualTo(AgentUpThemeColors.TextMuted));
        });
    }

    [Test]
    public async Task LoadAsync_keepsCurrentMetrics_whileRefreshingTheSameWorkspace()
    {
        var hang = new TaskCompletionSource<WorkspaceOverviewDto?>();
        var fake = new OverviewApiFake();
        var view = new WorkspaceOverviewViewModel(new WorkspacesController(new WorkspaceListService(fake)));
        await view.LoadAsync("ws-1");
        fake.NextOverview = hang.Task;

        var pending = view.LoadAsync("ws-1");

        Assert.Multiple(() =>
        {
            Assert.That(view.ShowSkeleton, Is.False);
            Assert.That(view.DisplayName, Is.EqualTo("Agent Up"));
            Assert.That(view.Cpu, Is.EqualTo("12.5%"));
        });

        hang.SetResult(new WorkspaceOverviewDto(
            "ws-1",
            "Agent Up",
            "/repo",
            "/worktree",
            "main",
            "abcdef123456",
            "Running",
            20,
            4096,
            5 * 1024 * 1024,
            3,
            4));
        await pending;

        Assert.That(view.Cpu, Is.EqualTo("20.0%"));
    }

    [Test]
    public void FileName_slugifiesTheWorkspaceDisplayName()
    {
        Assert.That(WorkspaceOverviewViewModel.FileName("Harbor Shop"), Is.EqualTo("agent-up-report-Harbor-Shop.html"));
        Assert.That(WorkspaceOverviewViewModel.FileName("   "), Is.EqualTo("agent-up-report.html"));
    }

    [Test]
    public async Task ExportReportAsync_savesTheHtmlReport()
    {
        var fake = new OverviewApiFake { ReportHtml = "<html>Harbor Shop</html>" };
        var save = new RecordingSavePrompt();
        var view = new WorkspaceOverviewViewModel(new WorkspacesController(new WorkspaceListService(fake)), save);
        await view.LoadAsync("ws-1");

        await view.ExportReportAsync();

        Assert.Multiple(() =>
        {
            Assert.That(save.FileName, Is.EqualTo("agent-up-report-Agent-Up.html"));
            Assert.That(save.Html, Is.EqualTo("<html>Harbor Shop</html>"));
            Assert.That(view.ErrorMessage, Is.Null);
            Assert.That(view.IsExporting, Is.False);
        });
    }

    [Test]
    public void SetHeldWork_showsTheIssueOrEpicUntilCleared()
    {
        var view = new WorkspaceOverviewViewModel(new WorkspacesController(new WorkspaceListService(new OverviewApiFake())));

        view.SetHeldWork("Epic", "#1");
        Assert.Multiple(() =>
        {
            Assert.That(view.HasHeldWork, Is.True);
            Assert.That(view.HeldWorkRepo, Is.EqualTo("Epic"));
            Assert.That(view.HeldWorkTask, Is.EqualTo("#1"));
        });

        view.SetHeldWork(null, "#1");
        Assert.That(view.HasHeldWork, Is.False);
    }

    [Test]
    public async Task LoadAsync_namesAMissingBranchAsNotOnGit()
    {
        var fake = new OverviewApiFake();
        fake.NextOverview = Task.FromResult<WorkspaceOverviewDto?>(new WorkspaceOverviewDto(
            "ws-1",
            "Agent Up",
            "/repo",
            "/worktree",
            "",
            "abcdef123456",
            "Running",
            1,
            1024,
            2048,
            1,
            1));
        var view = new WorkspaceOverviewViewModel(new WorkspacesController(new WorkspaceListService(fake)));

        await view.LoadAsync("ws-1");

        Assert.That(view.Branch, Is.EqualTo("not on a git branch"));
    }

    [Test]
    public async Task ExportReportAsync_reportsWhenSavingIsUnavailable()
    {
        var view = new WorkspaceOverviewViewModel(new WorkspacesController(new WorkspaceListService(new OverviewApiFake())));
        await view.LoadAsync("ws-1");

        await view.ExportReportAsync();

        Assert.That(view.ErrorMessage, Is.EqualTo("Saving a report is not available."));
    }

    private sealed class RecordingSavePrompt : IReviewReportSavePrompt
    {
        public string? FileName { get; private set; }
        public string? Html { get; private set; }

        public Task<bool> SaveAsync(string suggestedFileName, string html, CancellationToken cancellationToken = default)
        {
            FileName = suggestedFileName;
            Html = html;
            return Task.FromResult(true);
        }
    }

    private sealed class OverviewApiFake : IWorkspaceApiProvider
    {
        public Task<WorkspaceOverviewDto?>? NextOverview { get; set; }
        public string? ReportHtml { get; set; }
        public Task<List<WorkspaceDto>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<List<WorkspaceDto>>([]);

        public Task<WorkspaceDto?> GetByIdAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<WorkspaceDto?>(null);

        public Task<WorkspaceDto> CloneAsync(CloneSourceRequestDto request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<WorkspaceDto> RefreshCloneAsync(string workspaceId, string? revision = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task StartAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task StopAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DeleteAsync(string workspaceId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<WorkspaceOverviewDto?> GetOverviewAsync(string workspaceId, CancellationToken cancellationToken = default)
        {
            if (NextOverview is not null)
            {
                var pending = NextOverview;
                NextOverview = null;
                return pending.WaitAsync(cancellationToken);
            }

            return Task.FromResult<WorkspaceOverviewDto?>(new WorkspaceOverviewDto(
                workspaceId,
                "Agent Up",
                "/repo",
                "/worktree",
                "main",
                "abcdef123456",
                "Running",
                12.5,
                2048,
                5 * 1024 * 1024,
                3,
                4));
        }

        public Task<string?> GetReviewReportHtmlAsync(string workspaceId, CancellationToken cancellationToken = default)
            => Task.FromResult(ReportHtml);
    }
}
