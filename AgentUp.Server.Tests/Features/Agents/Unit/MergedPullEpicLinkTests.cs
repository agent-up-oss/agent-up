using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class MergedPullEpicLinkTests
{
    [Test]
    public void ClosedTicketNumber_readsTheAgentUpIssueBranch()
    {
        Assert.That(MergedPullEpicLink.ClosedTicketNumber("anything", "agent-up/issue-57"), Is.EqualTo(57));
    }

    [Test]
    public void ClosedTicketNumber_readsAClosesLineWhenTheBranchDoesNotNameOne()
    {
        Assert.That(
            MergedPullEpicLink.ClosedTicketNumber("Closes #12\n\nShips the cart.", "feature/cart"),
            Is.EqualTo(12));
    }

    [Test]
    public void ClosedTicketNumber_prefersTheBranchOverTheBody()
    {
        Assert.That(
            MergedPullEpicLink.ClosedTicketNumber("Fixes #9", "agent-up/issue-3"),
            Is.EqualTo(3));
    }

    [Test]
    public void ClosedTicketNumber_isNullWhenNeitherNamesATicket()
    {
        Assert.That(MergedPullEpicLink.ClosedTicketNumber("No ticket here.", "topic"), Is.Null);
    }

    [Test]
    public void ClosedTicketNumber_isNullWhenTheBodyIsBlank()
    {
        Assert.That(MergedPullEpicLink.ClosedTicketNumber("  ", "topic"), Is.Null);
    }
}
