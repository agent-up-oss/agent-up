using AgentUp.Server.Tests.Support;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Services;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class TaskWorkPromptsTests
{
    [Test]
    public void Next_sends_the_dev_reviewer_to_the_diff_and_forbids_writes()
    {
        var prompt = TaskWorkService.Next(TeamMemberKind.DevReviewer, Task());

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.Contain("git diff origin/main...HEAD"));
            Assert.That(prompt, Does.Contain("submit_review"));
            Assert.That(prompt, Does.Contain("You may not change any file"));
        });
    }

    [Test]
    public void Next_sends_the_pm_reviewer_to_the_interface_never_to_code()
    {
        var prompt = TaskWorkService.Next(TeamMemberKind.PmReviewer, Task());

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.Contain("without reading code"));
            Assert.That(prompt, Does.Contain("browser_screenshot"));
            Assert.That(prompt, Does.Contain("submit_review"));
        });
    }

    [Test]
    public void Next_names_every_security_tool_for_the_security_researcher()
    {
        var prompt = TaskWorkService.Next(TeamMemberKind.SecurityResearcher, Task());

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.Contain("security_fingerprint"));
            Assert.That(prompt, Does.Contain("security_port_scan"));
            Assert.That(prompt, Does.Contain("security_directory_scan"));
            Assert.That(prompt, Does.Contain("security_vulnerability_scan"));
            Assert.That(prompt, Does.Contain("security_sql_inject"));
            Assert.That(prompt, Does.Contain("security_credential_brute"));
            Assert.That(prompt, Does.Contain("submit_review"));
        });
    }

    [Test]
    public void Next_tells_an_author_to_change_files_and_submit_work()
    {
        var prompt = TaskWorkService.Next(TeamMemberKind.Author, Task());

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.Contain("Change the files the issue needs"));
            Assert.That(prompt, Does.Contain("submit_work"));
        });
    }

    [Test]
    public void Next_tells_an_author_sent_back_to_address_every_finding()
    {
        var prompt = TaskWorkService.Next(TeamMemberKind.Author, Task() with { Stage = TaskStage.ChangesRequested });

        Assert.Multiple(() =>
        {
            Assert.That(prompt, Does.Contain("Address every review, finding, failing check and comment"));
            Assert.That(prompt, Does.Contain("Do not commit or push yourself"));
        });
    }

    private static QueuedTask Task() => new(
        "3", "harbor", "storefront", 3, "Call the bell bronze", "In src/catalog.js replace Brass with Bronze.",
        "https://example.test/issues/3", DateTimeOffset.UnixEpoch,
        Proposal: ServerDomain.TaskProposal().Numbered("4").At("https://example.test/pulls/4").From("agent-up/issue-3").Build());
}
