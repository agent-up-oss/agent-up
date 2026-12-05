using AgentUp.Server.Features.Security.Providers;

namespace AgentUp.Server.Tests.Features.Security.Provider;

[TestFixture]
public sealed class SecurityWordlistsTests
{
    private string? _root;
    private string? _savedSecListsRoot;

    /// <summary>Arranges one isolated scratch root per test and hides any host SecLists install.</summary>
    private string ScratchRoot()
    {
        _savedSecListsRoot = Environment.GetEnvironmentVariable("AGENTUP_SECLISTS_ROOT");
        Environment.SetEnvironmentVariable("AGENTUP_SECLISTS_ROOT", null);
        _root = Path.Join(Path.GetTempPath(), "agentup-wordlists-" + Guid.NewGuid().ToString("N"));
        return _root;
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("AGENTUP_SECLISTS_ROOT", _savedSecListsRoot);
        if (_root is null)
            return;
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException ex)
        {
            TestContext.Progress.WriteLine($"wordlist test root left behind: {ex.Message}");
        }
    }

    [Test]
    public async Task EnsureAsync_materializes_a_usable_fallback_into_the_scratch_root()
    {
        var root = ScratchRoot();
        var wordlists = new SecurityWordlists(root);

        var path = await wordlists.EnsureAsync("main", SecurityWordlists.UserList, CancellationToken.None);
        var content = await File.ReadAllTextAsync(path);

        Assert.Multiple(() =>
        {
            Assert.That(path, Is.EqualTo(Path.Join(root, "main", "wordlists", "usernames.txt")));
            Assert.That(content, Does.Contain("admin").And.Contain("root"));
        });
    }

    [Test]
    public async Task EnsureAsync_prefers_the_seclists_install_and_caches_it()
    {
        var root = ScratchRoot();
        var seclists = Path.Join(root, "seclists");
        var source = Path.Join(seclists, "Passwords", "common.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "hunter2\n");
        Environment.SetEnvironmentVariable("AGENTUP_SECLISTS_ROOT", seclists);
        var wordlists = new SecurityWordlists(Path.Join(root, "scratch"));

        var path = await wordlists.EnsureAsync("main", SecurityWordlists.PasswordList, CancellationToken.None);
        var fetched = await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path, "edited\n");
        var again = await wordlists.EnsureAsync("main", SecurityWordlists.PasswordList, CancellationToken.None);
        var cached = await File.ReadAllTextAsync(again);

        Assert.Multiple(() =>
        {
            Assert.That(fetched, Is.EqualTo("hunter2\n"));
            Assert.That(again, Is.EqualTo(path));
            Assert.That(cached, Is.EqualTo("edited\n"));
        });
    }

    [Test]
    public void EnsureAsync_refuses_a_wordlist_kind_that_no_tool_declares()
    {
        var wordlists = new SecurityWordlists(ScratchRoot());

        Assert.ThrowsAsync<ArgumentException>(
            async () => await wordlists.EnsureAsync("main", "exploits", CancellationToken.None));
    }

    [Test]
    public void DirectoryFor_sanitizes_the_workspace_id_into_one_scratch_directory()
    {
        var root = ScratchRoot();
        var wordlists = new SecurityWordlists(root);

        var directory = wordlists.DirectoryFor("../../elsewhere");

        Assert.That(directory, Is.EqualTo(Path.Join(root, "______elsewhere", "wordlists")).And.Contains(root));
    }
}
