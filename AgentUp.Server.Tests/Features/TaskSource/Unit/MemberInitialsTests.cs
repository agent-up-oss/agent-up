using AgentUp.Server.Features.TaskSource.Models;

namespace AgentUp.Server.Tests.Features.TaskSource.Unit;

/// <summary>Initials read the way people expect them on a round banner.</summary>
[TestFixture]
public sealed class MemberInitialsTests
{
    [Test]
    public void TwoWordsGiveTheFirstLetterOfEachAndOneWordItsFirstLetter()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MemberInitials.From("Ann Lee"), Is.EqualTo("AL"));
            Assert.That(MemberInitials.From("dev-reviewer"), Is.EqualTo("DR"));
            Assert.That(MemberInitials.From("bob"), Is.EqualTo("B"));
            Assert.That(MemberInitials.From(" - "), Is.EqualTo(""));
            Assert.That(MemberInitials.From("𠮷"), Is.EqualTo("𠮷"));
        });
    }
}
