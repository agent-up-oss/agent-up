using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

[TestFixture]
public sealed class AgentCommandShellTests
{
    [Test]
    public void CommandEnvironment_passesToolsAndNoCredential()
    {
        var environment = AgentCommandShell.CommandEnvironment(
            new Dictionary<string, string>
            {
                ["PATH"] = "/tools",
                ["HOME"] = "/agent",
                ["OPENCODE_CONFIG_CONTENT"] = "{}",
                ["AGENT_UP_MODEL_PROXY_KEY"] = "key",
                ["SOMETHING_NEW"] = "value"
            },
            "/commands");

        Assert.Multiple(() =>
        {
            Assert.That(environment["PATH"], Is.EqualTo("/tools"));
            Assert.That(environment["HOME"], Is.EqualTo("/commands"));
            Assert.That(environment.Keys, Does.Not.Contain("OPENCODE_CONFIG_CONTENT")
                .And.Not.Contain("AGENT_UP_MODEL_PROXY_KEY").And.Not.Contain("SOMETHING_NEW"));
        });
    }

    [Test]
    public void Script_quotesPathsAndPassesTheCommandThroughUntouched()
    {
        var shell = new AgentCommandShell("/bwrap", "/bash", [new AgentSandboxMount("/it's here", true)], ["/it's here/socket"], [], "/commands",
            new Dictionary<string, string> { ["PATH"] = "$(id)" }, FreshProc: true).Script();

        Assert.Multiple(() =>
        {
            Assert.That(shell, Does.StartWith("#!/bash\nexec -c '/bwrap'"), "bubblewrap itself must not hold the agent's environment");
            Assert.That(shell, Does.Contain(@"'--bind' '/it'\''s here' '/it'\''s here'"));
            Assert.That(shell, Does.Contain(@"'/it'\''s here' '--tmpfs' '/it'\''s here/socket'"), "hidden after the mount that holds it");
            Assert.That(shell, Does.Contain("'--setenv' 'PATH' '$(id)'"));
            Assert.That(shell, Does.EndWith("-- '/bash' \"$@\"\n"));
        });
    }
}
