using AgentUp.Verification.Features.Verification.Providers;
using AgentUp.Verification.Tests.Support;

namespace AgentUp.Verification.Tests.Features.Verification.Provider;

public sealed class ProcessCheckRunnerTests
{
    [Test]
    public async Task Runs_the_platform_shell_and_captures_output_and_failure_status()
    {
        var command = OperatingSystem.IsWindows() ? "echo check-output & exit /b 7" : "echo check-output; exit 7";
        var check = new CheckBuilder(VerificationDomain.ServerUnitCheck).WithCommand(command).Build();
        var outcome = await new ProcessCheckRunner().RunAsync(TestContext.CurrentContext.WorkDirectory, check, CancellationToken.None);
        Assert.That(outcome.ExitCode, Is.EqualTo(7));
        Assert.That(outcome.Output, Does.Contain("check-output"));
        Assert.That(outcome.Succeeded, Is.False);
    }
}
