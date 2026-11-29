using AgentUp.Server.Features.Git.DTOs;
using AgentUp.Server.Features.Git.Providers;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Git.Provider;

[TestFixture]
public sealed class GitWorkingTreeProviderTests
{
    private string _repository = null!;

    [SetUp]
    public async Task SetUp()
    {
        _repository = Path.Join(TestContext.CurrentContext.WorkDirectory, $"git-worktree-{Guid.NewGuid():N}");
        await TestGitRepository.InitializeAsync(_repository);
        Directory.CreateDirectory(Path.Join(_repository, "src", "app"));
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets\n");
        await File.WriteAllTextAsync(Path.Join(_repository, "src", "app", "main.cs"), "// main\n");
        await TestGitRepository.CommitAllAsync(_repository, "initial");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_repository))
            Directory.Delete(_repository, recursive: true);
    }

    [Test]
    public async Task GetChangesAsync_reportsModifiedUntrackedAndDeletedFiles()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        await File.WriteAllTextAsync(Path.Join(_repository, "src", "app", "util.cs"), "// util\n");
        File.Delete(Path.Join(_repository, "src", "app", "main.cs"));
        var provider = new GitWorkingTreeProvider();

        var changes = await provider.GetChangesAsync(_repository);

        Assert.That(changes.Select(change => change.Path),
            Is.EqualTo(new[] { "README.md", "src/app/main.cs", "src/app/util.cs" }));
        Assert.That(changes[0].Status, Is.EqualTo(GitChangeStatus.Modified));
        Assert.That(changes[1].Status, Is.EqualTo(GitChangeStatus.Deleted));
        Assert.That(changes[2].Status, Is.EqualTo(GitChangeStatus.Untracked));
    }

    [Test]
    public async Task GetWorktreeChangesAsync_namesChangesRelativeToAWorkspaceSubfolder()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        await File.WriteAllTextAsync(Path.Join(_repository, "src", "app", "main.cs"), "// changed\n");

        var changes = await new GitWorkingTreeProvider().GetWorktreeChangesAsync(Path.Join(_repository, "src"));

        Assert.That(changes.Select(change => change.Path), Is.EqualTo(new[] { "app/main.cs" }));
    }

    [Test]
    public async Task GetWorktreeChangesAsync_matchesTheRepositoryAtItsRoot()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");

        var changes = await new GitWorkingTreeProvider().GetWorktreeChangesAsync(_repository);

        Assert.That(changes.Select(change => change.Path), Is.EqualTo(new[] { "README.md" }));
    }

    [Test]
    public async Task GetChangesAsync_reportsRenameDestinationsOnce()
    {
        await TestGitRepository.RunAsync(_repository, "mv", "README.md", "READ.md");
        var provider = new GitWorkingTreeProvider();

        var changes = await provider.GetChangesAsync(_repository);

        Assert.That(changes.Select(change => change.Path), Is.EqualTo(new[] { "READ.md" }));
        Assert.That(changes[0].Status, Is.EqualTo(GitChangeStatus.Renamed));
    }

    [Test]
    public async Task GetChangesAsync_listsUntrackedFilesIndividuallyRatherThanTheirDirectory()
    {
        Directory.CreateDirectory(Path.Join(_repository, "docs", "guide"));
        await File.WriteAllTextAsync(Path.Join(_repository, "docs", "guide", "a.md"), "a\n");
        await File.WriteAllTextAsync(Path.Join(_repository, "docs", "guide", "b.md"), "b\n");
        var provider = new GitWorkingTreeProvider();

        var changes = await provider.GetChangesAsync(_repository);

        Assert.That(changes.Select(change => change.Path),
            Is.EqualTo(new[] { "docs/guide/a.md", "docs/guide/b.md" }));
    }

    [Test]
    public async Task GetFileDiffAsync_returnsATrackedFileDiff()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        var provider = new GitWorkingTreeProvider();

        var diff = await provider.GetFileDiffAsync(_repository, "README.md");

        Assert.That(diff!.Status, Is.EqualTo(GitChangeStatus.Modified));
        Assert.That(diff.IsBinary, Is.False);
        Assert.That(diff.Diff, Does.Contain("+widgets changed"));
    }

    [Test]
    public async Task GetFileDiffAsync_returnsAnUntrackedFileDiff()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "NOTES.md"), "notes\n");
        var provider = new GitWorkingTreeProvider();

        var diff = await provider.GetFileDiffAsync(_repository, "NOTES.md");

        Assert.That(diff!.Status, Is.EqualTo(GitChangeStatus.Untracked));
        Assert.That(diff.Diff, Does.Contain("+notes"));
    }

    [Test]
    public async Task GetFileDiffAsync_returnsNullForAnUnchangedFile()
    {
        var provider = new GitWorkingTreeProvider();

        Assert.That(await provider.GetFileDiffAsync(_repository, "README.md"), Is.Null);
    }

    [TestCase("../outside.txt")]
    [TestCase(":(glob)**/*.cs")]
    [TestCase("--output=/tmp/pwned")]
    public async Task GetFileDiffAsync_rejectsUnsafePaths(string path)
    {
        var provider = new GitWorkingTreeProvider();

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.GetFileDiffAsync(_repository, path));
    }

    [Test]
    public async Task CommitAsync_commitsOnlySelectedFilesAndLeavesTheRestUnstaged()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        await File.WriteAllTextAsync(Path.Join(_repository, "src", "app", "util.cs"), "// util\n");
        var provider = new GitWorkingTreeProvider();

        var commit = await provider.CommitAsync(_repository, ["src/app/util.cs"], "feat(App): add util");

        Assert.That(commit, Has.Length.EqualTo(40));
        Assert.That(await TestGitRepository.ReadAsync(_repository, "log", "-1", "--pretty=%s"),
            Is.EqualTo("feat(App): add util"));
        Assert.That(await TestGitRepository.ReadAsync(_repository, "diff-tree", "--no-commit-id", "--name-only", "-r", "HEAD"),
            Is.EqualTo("src/app/util.cs"));

        var remaining = await provider.GetChangesAsync(_repository);
        Assert.That(remaining.Select(change => change.Path), Is.EqualTo(new[] { "README.md" }));
    }

    [Test]
    public async Task CommitAsync_commitsDeletions()
    {
        File.Delete(Path.Join(_repository, "src", "app", "main.cs"));
        var provider = new GitWorkingTreeProvider();

        await provider.CommitAsync(_repository, ["src/app/main.cs"], "fix(App): drop main");

        Assert.That(await provider.GetChangesAsync(_repository), Is.Empty);
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task CommitAsync_rejectsEmptyCommitMessages(string message)
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.CommitAsync(_repository, ["README.md"], message));

        Assert.That(exception!.Message, Does.Contain("Commit message"));
    }

    [TestCase(".")]
    [TestCase("./")]
    [TestCase("src")]
    [TestCase("src/app")]
    public async Task CommitAsync_rejectsPathsThatAreNotASingleChangedFile(string path)
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        await File.WriteAllTextAsync(Path.Join(_repository, "src", "app", "main.cs"), "// changed\n");
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.CommitAsync(_repository, [path], "chore: sweep"));

        Assert.That(exception!.Message, Does.Contain("not a changed file"));
        Assert.That(await provider.GetChangesAsync(_repository), Has.Count.EqualTo(2),
            "a rejected selection must leave every change in the worktree");
    }

    [Test]
    public async Task CommitAsync_rejectsAFileWithoutChanges()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.CommitAsync(_repository, ["src/app/main.cs"], "chore: untouched"));

        Assert.That(exception!.Message, Does.Contain("not a changed file"));
    }

    // A backslash is a legal character in a Unix file name, so the path git reports must survive
    // unchanged into the diff and commit calls. Windows cannot create such a file at all.
    [Test]
    [Platform("Unix")]
    public async Task ChangedPathsWithBackslashesRoundTripThroughDiffAndCommit()
    {
        var name = "odd\\name.cs";
        await File.WriteAllTextAsync(Path.Join(_repository, name), "// odd\n");
        var provider = new GitWorkingTreeProvider();

        var changes = await provider.GetChangesAsync(_repository);
        var reported = changes.Single(change => change.Path.Contains("odd", StringComparison.Ordinal)).Path;

        Assert.That(reported, Is.EqualTo(name));
        Assert.That(await provider.GetFileDiffAsync(_repository, reported), Is.Not.Null);

        await provider.CommitAsync(_repository, [reported], "feat(App): add odd name");

        Assert.That(await provider.GetChangesAsync(_repository), Is.Empty);
    }

    [Test]
    public async Task CommitAsync_propagatesCancellationInsteadOfLeavingGitRunning()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        var provider = new GitWorkingTreeProvider();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        Assert.That(
            await Assert.CatchAsync(async () => await provider.CommitAsync(
                _repository,
                ["README.md"],
                "fix(App): change readme",
                cancellation.Token)),
            Is.AssignableTo<OperationCanceledException>());
    }

    [Test]
    public async Task CommitAsync_rejectsAnEmptyFileSelection()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.CommitAsync(_repository, [], "chore: nothing"));

        Assert.That(exception!.Message, Does.Contain("at least one file"));
    }

    [Test]
    public async Task CommitAsync_skipsVanishedNewFilesAndCommitsTheRest()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        var ghostDirectory = Path.Join(_repository, "AgentUp.Capabilities.Agents");
        Directory.CreateDirectory(ghostDirectory);
        var ghost = Path.Join(ghostDirectory, "Adapter.cs");
        await File.WriteAllTextAsync(ghost, "// ghost\n");
        await TestGitRepository.RunAsync(_repository, "add", "--", "AgentUp.Capabilities.Agents/Adapter.cs");
        File.Delete(ghost);
        Directory.Delete(ghostDirectory);
        var provider = new GitWorkingTreeProvider();

        var commit = await provider.CommitAsync(
            _repository,
            ["README.md", "AgentUp.Capabilities.Agents/Adapter.cs"],
            "fix(App): keep the real change");

        Assert.That(commit, Has.Length.EqualTo(40));
        Assert.That(await TestGitRepository.ReadAsync(_repository, "diff-tree", "--no-commit-id", "--name-only", "-r", "HEAD"),
            Is.EqualTo("README.md"));
        Assert.That(await provider.GetChangesAsync(_repository), Is.Empty);
    }

    [Test]
    public async Task DiscardAsync_restoresTrackedFilesAndRemovesUntrackedFiles()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "README.md"), "widgets changed\n");
        await File.WriteAllTextAsync(Path.Join(_repository, "NOTES.md"), "notes\n");
        var provider = new GitWorkingTreeProvider();

        await provider.DiscardAsync(_repository, ["README.md", "NOTES.md"]);

        Assert.That(await File.ReadAllTextAsync(Path.Join(_repository, "README.md")), Is.EqualTo("widgets\n"));
        Assert.That(File.Exists(Path.Join(_repository, "NOTES.md")), Is.False);
        Assert.That(await provider.GetChangesAsync(_repository), Is.Empty);
    }

    [Test]
    public async Task DiscardAsync_unstagesThenRemovesStagedAdditions()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "NOTES.md"), "notes\n");
        await TestGitRepository.RunAsync(_repository, "add", "--", "NOTES.md");
        var provider = new GitWorkingTreeProvider();

        await provider.DiscardAsync(_repository, ["NOTES.md"]);

        Assert.That(File.Exists(Path.Join(_repository, "NOTES.md")), Is.False);
        Assert.That(await provider.GetChangesAsync(_repository), Is.Empty);
    }

    [Test]
    public async Task GetHeadStateAsync_listsTheCurrentBranchAndSiblings()
    {
        await TestGitRepository.RunAsync(_repository, "switch", "-c", "topic");
        var provider = new GitWorkingTreeProvider();

        var head = await provider.GetHeadStateAsync(_repository);

        Assert.That(head.Branch, Is.EqualTo("topic"));
        Assert.That(head.LocalBranches, Does.Contain("main"));
        Assert.That(head.LocalBranches, Does.Contain("topic"));
        Assert.That(head.RemoteBranches, Is.Empty);
        Assert.That(head.Commit, Has.Length.EqualTo(40));
    }

    [Test]
    public async Task SwitchBranchAsync_checksOutAnExistingBranch()
    {
        await TestGitRepository.RunAsync(_repository, "switch", "-c", "topic");
        var provider = new GitWorkingTreeProvider();

        await provider.SwitchBranchAsync(_repository, "main", create: false);

        Assert.That((await provider.GetHeadStateAsync(_repository)).Branch, Is.EqualTo("main"));
    }

    [Test]
    public async Task SwitchBranchAsync_createsAndChecksOutANewBranch()
    {
        var provider = new GitWorkingTreeProvider();

        await provider.SwitchBranchAsync(_repository, "review", create: true);

        Assert.That((await provider.GetHeadStateAsync(_repository)).Branch, Is.EqualTo("review"));
    }

    [Test]
    public async Task SwitchBranchAsync_acceptsGitBranchNamesWithPlus()
    {
        var provider = new GitWorkingTreeProvider();

        await provider.SwitchBranchAsync(_repository, "release+hotfix", create: true);

        Assert.That((await provider.GetHeadStateAsync(_repository)).Branch, Is.EqualTo("release+hotfix"));
    }

    [TestCase("-c")]
    [TestCase("..")]
    public async Task SwitchBranchAsync_rejectsUnsafeBranchNames(string name)
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.SwitchBranchAsync(_repository, name, create: false));

        Assert.That(exception!.Message, Does.Contain("valid Git branch name"));
    }

    [Test]
    public async Task GetHeadStateAsync_includesADetachedHeadWhenItIsMissingFromTheBranchList()
    {
        await TestGitRepository.RunAsync(_repository, "switch", "--detach", "HEAD");
        var provider = new GitWorkingTreeProvider();

        var head = await provider.GetHeadStateAsync(_repository);

        Assert.That(head.Branch, Is.EqualTo("HEAD"));
        Assert.That(head.LocalBranches[0], Is.EqualTo("HEAD"));
    }

    [Test]
    public async Task CommitAsync_rejectsWhenEverySelectedFileHasVanished()
    {
        var ghostDirectory = Path.Join(_repository, "AgentUp.Capabilities.Agents");
        Directory.CreateDirectory(ghostDirectory);
        var ghost = Path.Join(ghostDirectory, "Adapter.cs");
        await File.WriteAllTextAsync(ghost, "// ghost\n");
        await TestGitRepository.RunAsync(_repository, "add", "--", "AgentUp.Capabilities.Agents/Adapter.cs");
        File.Delete(ghost);
        Directory.Delete(ghostDirectory);
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.CommitAsync(
                _repository,
                ["AgentUp.Capabilities.Agents/Adapter.cs"],
                "fix(App): keep nothing"));

        Assert.That(exception!.Message, Does.Contain("no longer in this worktree"));
    }

    [Test]
    public async Task DiscardAsync_rejectsAnEmptyFileSelection()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.DiscardAsync(_repository, []));

        Assert.That(exception!.Message, Does.Contain("at least one file"));
    }

    [Test]
    public async Task DiscardAsync_rejectsAFileWithoutChanges()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.DiscardAsync(_repository, ["README.md"]));

        Assert.That(exception!.Message, Does.Contain("not a changed file"));
    }

    [Test]
    public async Task DiscardAsync_rejectsWhenEverySelectedFileHasVanished()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "NOTES.md"), "notes\n");
        var provider = new GitWorkingTreeProvider();
        File.Delete(Path.Join(_repository, "NOTES.md"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.DiscardAsync(_repository, ["NOTES.md"]));

        Assert.That(exception!.Message, Does.Contain("not a changed file"));
    }

    [Test]
    public async Task SwitchBranchAsync_rejectsAnEmptyBranchName()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.SwitchBranchAsync(_repository, "  ", create: false));

        Assert.That(exception!.Message, Does.Contain("Branch is required"));
    }

    [Test]
    public async Task SwitchBranchAsync_rejectsBranchNamesWithNewlines()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.SwitchBranchAsync(_repository, "topic\nmain", create: false));

        Assert.That(exception!.Message, Does.Contain("valid Git branch name"));
    }

    [Test]
    public async Task GetChangesAsync_reportsGitFailuresFromANonRepositoryDirectory()
    {
        var provider = new GitWorkingTreeProvider();
        var directory = Path.Join(Path.GetTempPath(), $"not-git-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await provider.GetChangesAsync(directory));

            Assert.That(exception!.Message, Does.Contain("failed"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task GetChangesAsync_rejectsMalformedWorktreePathsBeforeLaunchingGit()
    {
        var provider = new GitWorkingTreeProvider();
        var path = Path.Join(TestContext.CurrentContext.WorkDirectory, "repo") + "\n--upload-pack=malicious";

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.GetChangesAsync(path));

        Assert.That(exception!.Message, Does.Contain("worktree path"));
    }

    [Test]
    public async Task GetHeadStateAsync_listsRemoteTrackingBranchesAndAheadBehind()
    {
        var origin = await CreateOriginWithTopicAsync();
        await TestGitRepository.RunAsync(_repository, "remote", "add", "origin", origin);
        await TestGitRepository.RunAsync(_repository, "fetch", "origin");
        await TestGitRepository.RunAsync(_repository, "branch", "--set-upstream-to", "origin/main", "main");
        var provider = new GitWorkingTreeProvider();

        var head = await provider.GetHeadStateAsync(_repository);

        Assert.That(head.RemoteBranches.Select(branch => $"{branch.Remote}/{branch.Name}"),
            Does.Contain("origin/main").And.Contain("origin/topic"));
        Assert.That(head.Upstream, Is.EqualTo("origin/main"));
        Assert.That(head.Ahead, Is.GreaterThanOrEqualTo(0));
        Assert.That(head.Behind, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public async Task CheckoutRemoteAsync_createsALocalTrackingBranch()
    {
        var origin = await CreateOriginWithTopicAsync();
        await TestGitRepository.RunAsync(_repository, "remote", "add", "origin", origin);
        await TestGitRepository.RunAsync(_repository, "fetch", "origin");
        var provider = new GitWorkingTreeProvider();

        await provider.CheckoutRemoteAsync(_repository, "topic");

        var head = await provider.GetHeadStateAsync(_repository);
        Assert.That(head.Branch, Is.EqualTo("topic"));
        Assert.That(head.LocalBranches, Does.Contain("topic"));
        Assert.That(head.Upstream, Is.EqualTo("origin/topic"));
    }

    [Test]
    public async Task CheckoutRemoteAsync_rejectsANameThatIsNotOnAnyRemote()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.CheckoutRemoteAsync(_repository, "missing"));

        Assert.That(exception!.Message, Does.Contain("No remote-tracking branch"));
    }

    [Test]
    public async Task FetchAsync_updatesRemoteTrackingBranches()
    {
        var origin = await CreateOriginWithTopicAsync();
        await TestGitRepository.RunAsync(_repository, "remote", "add", "origin", origin);
        var provider = new GitWorkingTreeProvider();

        await provider.FetchAsync(_repository, "origin");

        var head = await provider.GetHeadStateAsync(_repository);
        Assert.That(head.RemoteBranches.Select(branch => branch.Name), Does.Contain("topic"));
    }

    [Test]
    public async Task PullAsync_fastForwardsFromUpstream()
    {
        var origin = await CreateOriginWithTopicAsync();
        var clone = Path.Join(TestContext.CurrentContext.WorkDirectory, $"git-clone-{Guid.NewGuid():N}");
        await TestGitRepository.RunAsync(Path.GetDirectoryName(clone)!, "clone", origin, clone);
        await File.WriteAllTextAsync(Path.Join(origin, "later.md"), "later\n");
        await TestGitRepository.CommitAllAsync(origin, "later");
        var provider = new GitWorkingTreeProvider();

        await provider.PullAsync(clone, rebase: false);

        Assert.That(File.Exists(Path.Join(clone, "later.md")), Is.True);
        if (Directory.Exists(clone))
            Directory.Delete(clone, recursive: true);
    }

    [Test]
    public async Task PushAsync_publishesTheCurrentBranch()
    {
        var originWork = await CreateOriginWithTopicAsync();
        var origin = Path.Join(TestContext.CurrentContext.WorkDirectory, $"git-origin-bare-{Guid.NewGuid():N}.git");
        await TestGitRepository.RunAsync(Path.GetDirectoryName(origin)!, "clone", "--bare", originWork, origin);
        var clone = Path.Join(TestContext.CurrentContext.WorkDirectory, $"git-clone-{Guid.NewGuid():N}");
        await TestGitRepository.RunAsync(Path.GetDirectoryName(clone)!, "clone", origin, clone);
        await File.WriteAllTextAsync(Path.Join(clone, "from-clone.md"), "clone\n");
        await TestGitRepository.CommitAllAsync(clone, "from clone");
        var provider = new GitWorkingTreeProvider();

        await provider.PushAsync(clone, forceWithLease: false, setUpstream: false);

        Assert.That(await TestGitRepository.ReadAsync(origin, "log", "-1", "--pretty=%s"), Is.EqualTo("from clone"));
        if (Directory.Exists(clone))
            Directory.Delete(clone, recursive: true);
        if (Directory.Exists(origin))
            Directory.Delete(origin, recursive: true);
    }

    [Test]
    public async Task GetLogAsync_returnsDecoratedCommitsNewestFirst()
    {
        var provider = new GitWorkingTreeProvider();

        var log = await provider.GetLogAsync(_repository, 10);

        Assert.That(log.Commits, Has.Count.EqualTo(1));
        Assert.That(log.Commits[0].Subject, Is.EqualTo("initial"));
        Assert.That(log.Commits[0].Id, Has.Length.EqualTo(40));
        Assert.That(log.Commits[0].Refs, Does.Contain("HEAD").Or.Contain("main"));
    }

    [Test]
    public async Task GetLogAsync_pagesOlderCommitsFromSkipAndUntil()
    {
        await File.WriteAllTextAsync(Path.Join(_repository, "second.md"), "second\n");
        await TestGitRepository.CommitAllAsync(_repository, "second");
        await File.WriteAllTextAsync(Path.Join(_repository, "third.md"), "third\n");
        await TestGitRepository.CommitAllAsync(_repository, "third");
        var provider = new GitWorkingTreeProvider();

        var newest = await provider.GetLogAsync(_repository, 1);
        var skipped = await provider.GetLogAsync(_repository, 1, skip: 1);
        var older = await provider.GetLogAsync(_repository, 1, until: newest.Commits[0].Id);
        var last = await provider.GetLogAsync(_repository, 1, skip: 2);

        Assert.That(newest.Commits[0].Subject, Is.EqualTo("third"));
        Assert.That(newest.HasMore, Is.True);
        Assert.That(skipped.Commits[0].Subject, Is.EqualTo("second"));
        Assert.That(skipped.HasMore, Is.True);
        Assert.That(older.Commits[0].Subject, Is.EqualTo("second"));
        Assert.That(last.Commits[0].Subject, Is.EqualTo("initial"));
        Assert.That(last.HasMore, Is.False);
    }

    [Test]
    public async Task GetLogAsync_rejectsAnUnsafeUntilCursor()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.GetLogAsync(_repository, 1, until: "-n"));

        Assert.That(exception!.Message, Does.Contain("Log cursor must be a Git commit object name"));
    }

    [Test]
    public async Task FetchAsync_rejectsAnUnsafeRemoteName()
    {
        var provider = new GitWorkingTreeProvider();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await provider.FetchAsync(_repository, "-u"));

        Assert.That(exception!.Message, Does.Contain("Remote must be a valid Git remote name"));
    }

    private async Task<string> CreateOriginWithTopicAsync()
    {
        var origin = Path.Join(TestContext.CurrentContext.WorkDirectory, $"git-origin-{Guid.NewGuid():N}");
        await TestGitRepository.InitializeAsync(origin);
        await File.WriteAllTextAsync(Path.Join(origin, "ORIGIN.md"), "origin\n");
        await TestGitRepository.CommitAllAsync(origin, "origin");
        await TestGitRepository.RunAsync(origin, "switch", "-c", "topic");
        await File.WriteAllTextAsync(Path.Join(origin, "TOPIC.md"), "topic\n");
        await TestGitRepository.CommitAllAsync(origin, "topic");
        await TestGitRepository.RunAsync(origin, "switch", "main");
        return origin;
    }
}
