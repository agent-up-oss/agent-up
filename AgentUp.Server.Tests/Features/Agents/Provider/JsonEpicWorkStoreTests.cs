using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;

namespace AgentUp.Server.Tests.Features.Agents.Provider;

[TestFixture]
public sealed class JsonEpicWorkStoreTests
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
    public void Save_roundTripsItemsOnALaterRead()
    {
        var (directory, store) = Repository();
        var item = new EpicWorkItem(
            "epic:acme/widgets#3:pr:9",
            "github",
            "acme",
            "widgets",
            3,
            "Checkout",
            "A ticket landed.",
            "https://example.test/3",
            9,
            "mia");

        store.Save([item]);

        Assert.That(Store(directory).List(), Is.EqualTo(new[] { item }));
    }

    [Test]
    public void AddReceipt_replacesTheSameMergedPullAndSurvivesReload()
    {
        var (directory, store) = Repository();
        var first = new EpicAssessmentReceipt("acme", "widgets", 3, 9, DateTimeOffset.UnixEpoch);
        var second = new EpicAssessmentReceipt("acme", "widgets", 3, 9, DateTimeOffset.UtcNow);

        store.AddReceipt(first);
        store.AddReceipt(second);

        Assert.Multiple(() =>
        {
            Assert.That(store.Receipts(), Is.EqualTo(new[] { second }));
            Assert.That(Store(directory).Receipts().Single().MergedPullNumber, Is.EqualTo(9));
        });
    }

    [Test]
    public void List_isEmptyWhenTheFileIsMissingOrInvalid()
    {
        var (directory, store) = Repository();
        Assert.That(store.List(), Is.Empty);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Join(directory, "epic-work.json"), "not json");

        Assert.That(Store(directory).List(), Is.Empty);
    }

    private JsonEpicWorkStore Store(string directory) => new(directory);

    private (string Directory, JsonEpicWorkStore Store) Repository()
    {
        var directory = Path.Join(Path.GetTempPath(), $"agent-up-epic-work-{Guid.NewGuid():N}");
        _directories.Add(directory);
        return (directory, new JsonEpicWorkStore(directory));
    }
}
