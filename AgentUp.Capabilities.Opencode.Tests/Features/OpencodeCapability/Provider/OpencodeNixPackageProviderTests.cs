using System.Runtime.CompilerServices;
using AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Providers;

namespace AgentUp.Capabilities.Opencode.Tests.Features.OpencodeCapability.Provider;

[TestFixture]
public sealed class OpencodeNixPackageProviderTests
{
    [Test]
    public void The_inference_script_tests_the_release_the_capability_pins()
    {
        var script = File.ReadAllText(Path.Join(Repository(), ".github", "scripts", "run-opencode-inference.sh"));

        Assert.That(script, Does.Contain($"AGENTUP_OPENCODE_VERSION:-{OpencodeNixPackageProvider.Version}}}"));
        Assert.That(script, Does.Contain("@opencode/cli@"));
    }

    private static string Repository([CallerFilePath] string file = "")
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(file)!);
        while (!File.Exists(Path.Join(directory.FullName, "agent-up.sln")))
            directory = directory.Parent ?? throw new DirectoryNotFoundException("The repository root was not found.");
        return directory.FullName;
    }
}
