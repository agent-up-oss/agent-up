using AgentUp.Server.Features.Git.Providers;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Git.Provider;

/// <summary>
/// A file as the branch has it, which is what a member that cannot write the repository is held
/// to: an edit in the working tree, committed or not by anyone else, must not change what is read.
/// </summary>
[TestFixture]
public sealed class GitCommittedFileProviderTests
{
    [Test]
    public async Task ReadCommittedFileAsync_readsHeadAndIgnoresTheWorkingTreeCopy()
    {
        var repository = await RepositoryAsync();
        await File.WriteAllTextAsync(Path.Join(repository, "agent-up.json"), "{\"edited\":true}\n");

        var committed = await new GitWorkingTreeProvider().ReadCommittedFileAsync(repository, "agent-up.json");

        Assert.That(committed, Is.EqualTo("{\"name\":\"Harbor\"}\n"));
        Directory.Delete(repository, recursive: true);
    }

    [Test]
    public async Task ReadCommittedFileAsync_isNothingForAFileHeadDoesNotHave()
    {
        var repository = await RepositoryAsync();
        await File.WriteAllTextAsync(Path.Join(repository, "untracked.json"), "{}\n");

        var missing = await new GitWorkingTreeProvider().ReadCommittedFileAsync(repository, "untracked.json");

        Assert.That(missing, Is.Null);
        Directory.Delete(repository, recursive: true);
    }

    [Test]
    public async Task ReadCommittedFileAsync_readsRelativeToAWorkspaceInsideTheRepository()
    {
        var repository = await RepositoryAsync();
        var nested = Path.Join(repository, "apps", "web");
        Directory.CreateDirectory(nested);
        await File.WriteAllTextAsync(Path.Join(nested, "agent-up.json"), "{\"name\":\"Web\"}\n");
        await TestGitRepository.CommitAllAsync(repository, "nested");

        var committed = await new GitWorkingTreeProvider().ReadCommittedFileAsync(nested, "agent-up.json");

        Assert.That(committed, Is.EqualTo("{\"name\":\"Web\"}\n"));
        Directory.Delete(repository, recursive: true);
    }

    [TestCase("../outside.json")]
    [TestCase("/etc/passwd")]
    [TestCase("HEAD:agent-up.json")]
    [TestCase("")]
    public async Task ReadCommittedFileAsync_refusesAPathOutsideTheWorkspace(string path)
    {
        var repository = await RepositoryAsync();

        Assert.ThrowsAsync<InvalidOperationException>(() => new GitWorkingTreeProvider().ReadCommittedFileAsync(repository, path));
        Directory.Delete(repository, recursive: true);
    }

    private static async Task<string> RepositoryAsync()
    {
        var repository = Path.Join(TestContext.CurrentContext.WorkDirectory, $"git-committed-{Guid.NewGuid():N}");
        await TestGitRepository.InitializeAsync(repository);
        await File.WriteAllTextAsync(Path.Join(repository, "agent-up.json"), "{\"name\":\"Harbor\"}\n");
        await TestGitRepository.CommitAllAsync(repository, "initial");
        return repository;
    }
}
