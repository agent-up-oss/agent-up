using AgentUp.Desktop.Features.Interface.Services;

namespace AgentUp.Desktop.Tests.Features.Interface.Unit;

[TestFixture]
public sealed class TaskSheetMarkdownTests
{
    [Test]
    public void Parse_turnsHeadingsListsAndParagraphsIntoBlocks()
    {
        var blocks = TaskSheetMarkdown.Parse("""
            ## Checkout that never forgets

            A shopper can start a checkout, leave, and come back to the same cart.

            ### What this covers

            - The cart badge stays in step with the cart
            - Order confirmation names the tax
            """);

        Assert.Multiple(() =>
        {
            Assert.That(blocks.Select(block => block.Kind), Is.EqualTo(new[] { "heading", "paragraph", "heading", "list", "list" }));
            Assert.That(blocks[0].Text, Is.EqualTo("Checkout that never forgets"));
            Assert.That(blocks[0].Level, Is.EqualTo(2));
            Assert.That(blocks[2].Level, Is.EqualTo(3));
            Assert.That(blocks[3].Text, Is.EqualTo("The cart badge stays in step with the cart"));
        });
    }

    [Test]
    public void Parse_ignoresBlankMarkdownAndKeepsAHeadingLeftoverAsAParagraph()
    {
        var empty = TaskSheetMarkdown.Parse("  \n");
        var leftover = TaskSheetMarkdown.Parse("# Title\nStill on the same block.");

        Assert.Multiple(() =>
        {
            Assert.That(empty, Is.Empty);
            Assert.That(leftover.Select(block => block.Kind), Is.EqualTo(new[] { "heading", "paragraph" }));
            Assert.That(leftover[0].Text, Is.EqualTo("Title"));
            Assert.That(leftover[1].Text, Is.EqualTo("Still on the same block."));
        });
    }
}
