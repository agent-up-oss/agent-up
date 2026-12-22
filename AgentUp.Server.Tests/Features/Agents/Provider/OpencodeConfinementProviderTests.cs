using System.Text.Json;
using AgentUp.Server.Features.Agents.Providers;

namespace AgentUp.Server.Tests.Features.Agents.Provider;

[TestFixture]
public sealed class OpencodeConfinementProviderTests
{
    [Test]
    public void Apply_leavesAnotherAgentsEnvironmentAlone()
    {
        var environment = new Dictionary<string, string> { ["PATH"] = "/bin" };

        Assert.That(OpencodeConfinementProvider.Apply(environment, "/clone", "/home", "/shell"), Is.SameAs(environment));
    }

    [Test]
    public void Apply_loadsTheFirstInstructionFileTheRepositoryHas()
    {
        using var clone = new Clone();
        clone.Write("CLAUDE.md");
        var fallback = Instructions(clone);
        clone.Write("AGENTS.md");

        Assert.Multiple(() =>
        {
            Assert.That(fallback, Is.EqualTo(new[] { Path.Join(clone.Root, "CLAUDE.md") }));
            Assert.That(Instructions(clone), Is.EqualTo(new[] { Path.Join(clone.Root, "AGENTS.md") }));
        });
    }

    [Test]
    public void Apply_ignoresAnInstructionFileThatLinksOutOfTheClone()
    {
        using var clone = new Clone();
        using var elsewhere = new Clone();
        elsewhere.Write("token");
        File.CreateSymbolicLink(Path.Join(clone.Root, "AGENTS.md"), Path.Join(elsewhere.Root, "token"));

        Assert.That(Instructions(clone), Is.Empty);
    }

    [Test]
    public void Apply_ignoresAnInstructionFileThatLeavesTheCloneThroughALinkedDirectory()
    {
        using var clone = new Clone();
        using var elsewhere = new Clone();
        elsewhere.Write("token");
        Directory.CreateSymbolicLink(Path.Join(clone.Root, "hop"), elsewhere.Root);
        File.CreateSymbolicLink(Path.Join(clone.Root, "AGENTS.md"), Path.Join("hop", "token"));

        Assert.That(Instructions(clone), Is.Empty);
    }

    [Test]
    public void Apply_loadsAnInstructionFileThatLinksWithinTheClone()
    {
        using var clone = new Clone();
        clone.Write("CLAUDE.md");
        File.CreateSymbolicLink(Path.Join(clone.Root, "AGENTS.md"), "CLAUDE.md");

        Assert.That(Instructions(clone), Is.EqualTo(new[] { Path.Join(clone.Root, "AGENTS.md") }));
    }

    private static string[] Instructions(Clone clone)
    {
        var environment = new Dictionary<string, string> { ["OPENCODE_CONFIG_CONTENT"] = "{}" };
        var config = OpencodeConfinementProvider.Apply(environment, clone.Root, "/home", null)["OPENCODE_CONFIG_CONTENT"];
        return JsonDocument.Parse(config).RootElement.GetProperty("instructions").EnumerateArray().Select(item => item.GetString()!).ToArray();
    }

    private sealed class Clone : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("opencode-confinement-").FullName;

        public void Write(string name) => File.WriteAllText(Path.Join(Root, name), "text");

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
