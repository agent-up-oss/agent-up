using System.Diagnostics;
using AgentUp.Server.Features.Security.Providers;

namespace AgentUp.Server.Tests.Features.Security.Provider;

[TestFixture]
public sealed class SecurityToolCommandsTests
{
    [Test]
    [CancelAfter(30_000)]
    public void KillTree_stops_a_running_tool_process()
    {
        var process = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "sleep 30"]) { RedirectStandardOutput = false })!;

        SecurityToolCommands.KillTree(process);

        Assert.That(process.WaitForExit(5000), Is.True);
    }

    [Test]
    [CancelAfter(30_000)]
    public void KillTree_tolerates_a_process_that_already_exited()
    {
        var process = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "exit 0"]) { RedirectStandardOutput = false })!;
        process.WaitForExit();

        Assert.That(() => SecurityToolCommands.KillTree(process), Throws.Nothing);
    }
}
