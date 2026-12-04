using AgentUp.Server.Features.Security.Models;
using AgentUp.Server.Features.Security.Providers;

namespace AgentUp.Server.Tests.Features.Security.Provider;

[TestFixture]
public sealed class SecuritySandboxLaunchTests : IDisposable
{
    private readonly string _root = Path.Join(Path.GetTempPath(), "agentup-security-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var root in new[] { _root, _root + ".outside" })
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch (IOException ex)
            {
                TestContext.Progress.WriteLine($"security sandbox test root left behind: {ex.Message}");
            }
        }
    }

    [Test]
    public async Task RunAsync_refuses_a_command_outside_the_allowlist_before_starting_anything()
    {
        var runner = new SecuritySandboxRunner(_root);
        var invocation = new SecurityToolInvocation("security_port_scan", "sh", ["-c", "echo"], TimeSpan.FromSeconds(5));

        var outcome = await runner.RunAsync(invocation, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Started, Is.False);
            Assert.That(outcome.Error, Does.Contain("not an allowlisted security command"));
        });
    }

    [Test]
    public void ResolveOnPath_refuses_names_outside_the_allowlist_even_when_they_are_installed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SecurityToolCommands.ResolveOnPath("sh", Environment.GetEnvironmentVariable("PATH")), Is.Null);
            Assert.That(SecurityToolCommands.ResolveOnPath("rm", "/usr/bin"), Is.Null);
            Assert.That(SecurityToolCommands.ResolveOnPath("../nmap", "/usr/bin"), Is.Null);
        });
    }

    [Test]
    public void ResolveOnPath_finds_an_allowlisted_tool_through_the_search_path_only()
    {
        var bin = Path.Join(_root, "bin");
        Directory.CreateDirectory(bin);
        var tool = Path.Join(bin, "nmap");
        File.WriteAllText(tool, "#!/bin/sh\n");

        Assert.Multiple(() =>
        {
            Assert.That(SecurityToolCommands.ResolveOnPath("nmap", bin), Is.EqualTo(tool));
            Assert.That(SecurityToolCommands.ResolveOnPath("nmap", Path.Join(_root, "elsewhere")), Is.Null);
        });
    }

    [Test]
    public void SandboxArguments_confine_the_tool_but_keep_the_loopback_ports_reachable()
    {
        var wordlist = WriteWordlist();
        var runner = new SecuritySandboxRunner(_root);
        var invocation = new SecurityToolInvocation(
            "security_directory_scan", "gobuster", ["dir", "-u", "http://127.0.0.1:10001/", "-w", wordlist],
            TimeSpan.FromSeconds(10));

        var arguments = runner.SandboxArguments(invocation, "/nix/store/x/gobuster");
        var text = string.Join('\n', arguments);

        Assert.Multiple(() =>
        {
            Assert.That(arguments, Does.Contain("--unshare-pid").And.Contain("--cap-drop").And.Contain("ALL"));
            Assert.That(arguments, Does.Not.Contain("--unshare-net"));
            Assert.That(arguments, Does.Not.Contain("--die-with-parent"));
            Assert.That(arguments, Does.Contain("--clearenv"));
            Assert.That(text, Does.Contain("/nix/store/x/gobuster"));
        });
    }

    [Test]
    public void SandboxArguments_bind_wordlists_read_only_and_nothing_outside_the_security_root()
    {
        var wordlist = WriteWordlist();
        var outside = Path.Join(_root + ".outside", "secret.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "x");
        var runner = new SecuritySandboxRunner(_root);
        var invocation = new SecurityToolInvocation(
            "security_directory_scan", "gobuster", ["-w", wordlist, "--other", outside], TimeSpan.FromSeconds(10));

        var arguments = runner.SandboxArguments(invocation, "/nix/store/x/gobuster");

        var binds = new List<string>();
        for (var i = 0; i + 2 < arguments.Count; i++)
        {
            if (arguments[i] == "--ro-bind")
                binds.Add(arguments[i + 1]);
        }

        Assert.Multiple(() =>
        {
            Assert.That(binds, Does.Contain(Path.GetDirectoryName(wordlist)));
            Assert.That(binds, Does.Not.Contain(Path.GetDirectoryName(outside)));
        });
    }

    [Test]
    public void BuildStartInfo_clears_the_server_environment_to_the_three_values_the_tool_needs()
    {
        var startInfo = SecuritySandboxRunner.BuildStartInfo("/nix/store/x/nmap", ["-p", "10000"]);

        Assert.Multiple(() =>
        {
            Assert.That(startInfo.ArgumentList, Is.EqualTo(new[] { "-p", "10000" }));
            Assert.That(startInfo.Environment.Keys, Is.EquivalentTo(new[] { "PATH", "HOME", "LANG" }));
        });
    }

    [Test]
    public async Task Capture_stops_at_the_output_cap_and_reports_the_dropped_tail()
    {
        var sink = new System.Text.StringBuilder();
        var truncated = false;

        await SecuritySandboxRunner.CaptureAsync(
            ReaderOf(new string('x', SecuritySandboxRunner.OutputLimit * 2)), sink, () => truncated = true);

        Assert.Multiple(() =>
        {
            Assert.That(sink.Length, Is.EqualTo(SecuritySandboxRunner.OutputLimit));
            Assert.That(truncated, Is.True);
        });
    }

    [Test]
    public async Task Capture_at_the_exact_limit_is_not_reported_as_truncated()
    {
        var sink = new System.Text.StringBuilder();
        var truncated = false;

        await SecuritySandboxRunner.CaptureAsync(
            ReaderOf(new string('y', SecuritySandboxRunner.OutputLimit)), sink, () => truncated = true);

        Assert.Multiple(() =>
        {
            Assert.That(sink.Length, Is.EqualTo(SecuritySandboxRunner.OutputLimit));
            Assert.That(truncated, Is.False);
        });
    }

    [Test]
    public void Finalize_keeps_a_truncation_the_capture_already_observed()
    {
        var text = SecuritySandboxRunner.Finalize(
            new System.Text.StringBuilder(new string('x', SecuritySandboxRunner.OutputLimit)), truncatedAlready: true);

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.EndWith("[truncated]"));
            Assert.That(text.Length, Is.EqualTo(SecuritySandboxRunner.OutputLimit + "\n[truncated]".Length));
        });
    }

    [Test]
    public async Task ExecuteAsync_terminates_the_tool_and_reports_cancellation_when_the_caller_cancels()
    {
        var invocation = new SecurityToolInvocation(
            "security_port_scan", "nmap", [], TimeSpan.FromMinutes(1), "http://127.0.0.1:10001/");
        var startInfo = SecuritySandboxRunner.BuildStartInfo(Environment.ProcessPath!, ["--version"]);

        var outcome = await SecuritySandboxRunner.ExecuteAsync(
            invocation, startInfo, new CancellationToken(canceled: true));

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Started, Is.True);
            Assert.That(outcome.ExitCode, Is.Null);
            Assert.That(outcome.TimedOut, Is.False);
            Assert.That(outcome.Error, Does.Contain("cancelled"));
            Assert.That(outcome.Target, Is.EqualTo("http://127.0.0.1:10001/"));
        });
    }

    private static System.IO.StreamReader ReaderOf(string text) =>
        new(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)));

    private string WriteWordlist()
    {
        var directory = Path.Join(_root, "main", "wordlists");
        Directory.CreateDirectory(directory);
        var path = Path.Join(directory, "paths.txt");
        File.WriteAllText(path, "admin\n");
        return path;
    }
}
