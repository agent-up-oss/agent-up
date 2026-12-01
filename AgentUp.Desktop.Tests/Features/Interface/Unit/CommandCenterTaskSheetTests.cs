using AgentUp.Desktop.Features.Interface.Models;
using AgentUp.Desktop.Features.Interface.Services;
using AgentUp.Desktop.Tests.Support;

namespace AgentUp.Desktop.Tests.Features.Interface.Unit;

[TestFixture]
public sealed class CommandCenterTaskSheetTests
{
    [Test]
    public void Resolve_listsAnEpicsTicketsOpenFirstAndNamesItsManager()
    {
        var epic = new TaskSourceEpic(
            "M-1",
            1,
            "Checkout that never forgets",
            "https://example.test/milestones/1",
            2,
            1,
            Body: "A shopper can start a checkout.",
            Tickets:
            [
                new TaskSourceTicket("I-12", 12, "Remember the cart after leave", "https://example.test/12", State: "closed"),
                new TaskSourceTicket("I-57", 57, "Cart badge lags behind the cart", "https://example.test/57", State: "open", AssigneeLogin: "bob"),
            ]);
        var mia = TeamStandingComposition.Standing("mia", "Mia", role: TeamRoleKind.EpicManager);

        var detail = CommandCenterTaskSheet.Resolve(
            "M-1",
            "example/repository",
            [epic],
            [],
            null,
            [mia],
            [new TaskSourceMember("mia", "Mia", "M")]);

        Assert.Multiple(() =>
        {
            Assert.That(detail!.Kind, Is.EqualTo("epic"));
            Assert.That(detail.Tickets.Select(ticket => ticket.Number), Is.EqualTo(new[] { 57, 12 }));
            Assert.That(detail.Tickets.Select(ticket => ticket.State), Is.EqualTo(new[] { "open", "closed" }));
            Assert.That(detail.Tickets[0].Url, Is.EqualTo("https://example.test/57"));
            Assert.That(detail.Managers.Single().WorkspaceId, Is.EqualTo("mia"));
        });
    }

    [Test]
    public void Resolve_readsTicketStateFromTheHostWhenTheQueueDoesNotHoldIt()
    {
        var epic = new TaskSourceEpic(
            "M-1",
            1,
            "Checkout that never forgets",
            "u",
            1,
            0,
            Tickets: [new TaskSourceTicket("I-57", 57, "Cart badge", "https://example.test/57", State: "open")]);

        var detail = CommandCenterTaskSheet.Resolve("M-1", "example/repository", [epic], [], null, [], null);

        Assert.That(detail!.Tickets.Single().State, Is.EqualTo("open"));
    }

    [Test]
    public void Resolve_aTicketOpensBackToItsEpic()
    {
        var epic = new TaskSourceEpic(
            "M-1",
            1,
            "Checkout that never forgets",
            "u",
            1,
            1,
            Tickets: [new TaskSourceTicket("I-57", 57, "Cart badge", "https://example.test/57", State: "open")]);

        var detail = CommandCenterTaskSheet.Resolve("I-57", "example/repository", [epic], [], null, [], null);

        Assert.Multiple(() =>
        {
            Assert.That(detail!.Kind, Is.EqualTo("issue"));
            Assert.That(detail.Epic!.Id, Is.EqualTo("M-1"));
            Assert.That(detail.Url, Is.EqualTo("https://example.test/57"));
        });
    }

    [Test]
    public void Managers_fallBackToTheTeamWhenNoneOfThemAreOnTheRepository()
    {
        var listed = CommandCenterTaskSheet.Managers(
            [TeamStandingComposition.Standing("mia", "Mia", role: TeamRoleKind.EpicManager)],
            [new TaskSourceMember("bob", "Bob", "B")]);

        Assert.That(listed.Single().WorkspaceId, Is.EqualTo("mia"));
    }
}
