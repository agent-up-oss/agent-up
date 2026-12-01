using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class AgentLifecycleKeysTests
{
    [Test]
    public void TicketProposalAndEpic_spellTheWorkTheyBind()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AgentLifecycleKeys.Ticket("acme", "widgets", 7), Is.EqualTo("ticket:acme/widgets#7"));
            Assert.That(AgentLifecycleKeys.Proposal("acme", "widgets", "42"), Is.EqualTo("proposal:acme/widgets#42"));
            Assert.That(AgentLifecycleKeys.Epic("acme", "widgets", 3), Is.EqualTo("epic:acme/widgets#3"));
        });
    }

    [Test]
    public void ParseEpic_readsTheEpicFromAQueueIdThatAlsoNamesTheMergedPull()
    {
        var parsed = AgentLifecycleKeys.ParseEpic("epic:acme/widgets#3:pr:42");

        Assert.That(parsed, Is.EqualTo(("acme", "widgets", 3)));
    }

    [Test]
    public void ParseEpic_readsABareEpicKeyAndRejectsJunk()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AgentLifecycleKeys.ParseEpic("epic:acme/widgets#3"), Is.EqualTo(("acme", "widgets", 3)));
            Assert.That(AgentLifecycleKeys.ParseEpic("ticket:acme/widgets#3"), Is.Null);
            Assert.That(AgentLifecycleKeys.ParseEpic("epic:"), Is.Null);
            Assert.That(AgentLifecycleKeys.ParseEpic("epic:acme/widgets#x"), Is.Null);
        });
    }
}
