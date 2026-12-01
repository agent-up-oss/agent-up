using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;

namespace AgentUp.Server.Tests.Features.Agents.Provider;

[TestFixture]
public sealed class FileInProcessTranscriptStoreTests
{
    private readonly List<string> _directories = [];

    [TearDown]
    public void TearDown()
    {
        foreach (var directory in _directories.Where(Directory.Exists))
            Directory.Delete(directory, true);
        _directories.Clear();
    }

    [Test]
    public void Save_roundTripsTheConversationForThatSession()
    {
        var (directory, store) = Repository();
        var history = new[] { new InProcessChatMessage("user", "Judge the epic.") };

        store.Save("mia", "session-1", history);

        Assert.That(Store(directory).Load("mia", "session-1")!.Single().Content, Is.EqualTo("Judge the epic."));
    }

    [Test]
    public void Load_isNullWhenTheSessionHasNoFile()
    {
        Assert.That(Store().Load("mia", "missing"), Is.Null);
    }

    [Test]
    public void Save_keepsSessionsForDifferentWorkspacesApart()
    {
        var store = Store();
        store.Save("mia", "session-1", [new InProcessChatMessage("user", "Mia")]);
        store.Save("lucy", "session-1", [new InProcessChatMessage("user", "Lucy")]);

        Assert.Multiple(() =>
        {
            Assert.That(store.Load("mia", "session-1")!.Single().Content, Is.EqualTo("Mia"));
            Assert.That(store.Load("lucy", "session-1")!.Single().Content, Is.EqualTo("Lucy"));
        });
    }

    [Test]
    public void Load_isNullWhenTheFileIsNotJson()
    {
        var (directory, store) = Repository();
        store.Save("mia", "session-1", [new InProcessChatMessage("user", "Judge the epic.")]);
        File.WriteAllText(Directory.GetFiles(Path.Join(directory, "in-process-sessions"), "*.json").Single(), "{not json");

        Assert.That(store.Load("mia", "session-1"), Is.Null);
    }

    [Test]
    public void Save_refusesABlankWorkspaceOrSession()
    {
        var store = Store();

        Assert.Multiple(() =>
        {
            Assert.That(() => store.Save(" ", "session-1", []), Throws.ArgumentException);
            Assert.That(() => store.Save("mia", " ", []), Throws.ArgumentException);
        });
    }

    [Test]
    public void Save_keepsAWorkspaceIdFromLeavingTheStore()
    {
        var (directory, store) = Repository();
        var outside = Path.GetFullPath(Path.Join(directory, "..", "escape.json"));

        store.Save("../escape", "session-1", [new InProcessChatMessage("user", "stay")]);

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(outside), Is.False);
            Assert.That(store.Load("../escape", "session-1")!.Single().Content, Is.EqualTo("stay"));
            Assert.That(Directory.GetFiles(Path.Join(directory, "in-process-sessions"), "*.json").Length, Is.EqualTo(1));
        });
    }

    private FileInProcessTranscriptStore Store() => Repository().Store;

    private FileInProcessTranscriptStore Store(string directory) => new(directory);

    private (string Directory, FileInProcessTranscriptStore Store) Repository()
    {
        var directory = Path.Join(Path.GetTempPath(), $"agent-up-in-process-{Guid.NewGuid():N}");
        _directories.Add(directory);
        return (directory, new FileInProcessTranscriptStore(directory));
    }
}
