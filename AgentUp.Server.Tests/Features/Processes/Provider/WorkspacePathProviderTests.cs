using AgentUp.Server.Shared.Providers;

namespace AgentUp.Server.Tests.Features.Processes.Provider;

[TestFixture]
public sealed class WorkspacePathProviderTests
{
    [Test]
    public void ResolveWorkspaceRootFile_AllowsNestedPathUnderWorkspaceRoot()
    {
        var root = Path.Join(Path.GetTempPath(), "AgentUp-Tests", Guid.NewGuid().ToString());
        var envDirectory = Path.Join(root, "Examples", "full-stack-react");
        Directory.CreateDirectory(envDirectory);
        var envPath = Path.Join(envDirectory, "database.env");
        File.WriteAllText(envPath, "POSTGRES_DB=agentup");

        try
        {
            var resolved = WorkspacePathProvider.ResolveWorkspaceRootFile(
                root,
                "Examples/full-stack-react/database.env",
                "Environment file");

            Assert.That(resolved, Is.EqualTo(envPath));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void ResolveWorkspaceRootFile_RejectsAbsolutePath()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            WorkspacePathProvider.ResolveWorkspaceRootFile("/tmp", "/etc/passwd", "Environment file"));

        Assert.That(ex!.Message, Does.Contain("must be relative to the workspace root"));
    }

    [Test]
    public void ResolveWorkspaceRootFile_RejectsSymlinkThatEscapesWorkspaceRoot()
    {
        var root = Path.Join(Path.GetTempPath(), "AgentUp-Tests", Guid.NewGuid().ToString());
        var outside = Path.Join(Path.GetTempPath(), "AgentUp-Tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Join(outside, "database.env"), "POSTGRES_DB=agentup");
        Directory.CreateSymbolicLink(Path.Join(root, "linked"), outside);

        try
        {
            var ex = Assert.Throws<InvalidOperationException>(() =>
                WorkspacePathProvider.ResolveWorkspaceRootFile(
                    root,
                    "linked/database.env",
                    "Environment file"));

            Assert.That(ex!.Message, Does.Contain("must stay under the workspace root"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            if (Directory.Exists(outside))
                Directory.Delete(outside, recursive: true);
        }
    }

    [TestCase("hop/secret", false)]
    [TestCase("../outside/secret", false)]
    [TestCase("hop/../root/inside", true)]
    [TestCase("inside", true)]
    [TestCase("link", false)]
    public void IsPhysicallyContained_followsEveryLinkOnTheWay(string target, bool contained)
    {
        var parent = Directory.CreateTempSubdirectory("workspace-path-").FullName;
        try
        {
            var root = Directory.CreateDirectory(Path.Join(parent, "root")).FullName;
            Directory.CreateDirectory(Path.Join(parent, "outside"));
            File.WriteAllText(Path.Join(parent, "outside", "secret"), "secret");
            File.WriteAllText(Path.Join(root, "inside"), "inside");
            Directory.CreateSymbolicLink(Path.Join(root, "hop"), Path.Join(parent, "outside"));
            File.CreateSymbolicLink(Path.Join(root, "link"), target);

            Assert.That(WorkspacePathProvider.IsPhysicallyContained(root, Path.Join(root, "link")), Is.EqualTo(contained));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }
}
