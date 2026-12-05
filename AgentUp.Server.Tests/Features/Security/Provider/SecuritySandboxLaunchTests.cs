using System.IO;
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
    [Platform(Include = "Linux")]
    [CancelAfter(30_000)]
    public async Task ExecuteAsync_reports_truncated_when_a_detached_child_keeps_holding_the_pipe_open()
    {
        var invocation = new SecurityToolInvocation(
            "security_port_scan", "sh", ["-c", "setsid sleep 5 & echo scanned"], TimeSpan.FromSeconds(5));
        var startInfo = SecuritySandboxRunner.BuildStartInfo("/bin/sh", ["-c", "setsid sleep 5 & echo scanned"]);

        var outcome = await SecuritySandboxRunner.ExecuteAsync(
            invocation, startInfo, CancellationToken.None, TimeSpan.FromMilliseconds(150));

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Output, Does.Contain("scanned"));
            Assert.That(outcome.Truncated, Is.True);
        });
    }

    [Test]
    public async Task DrainQuietly_waits_for_a_completed_capture_without_faulting()
    {
        Assert.That(await SecuritySandboxRunner.DrainQuietlyAsync(Task.CompletedTask), Is.Null);
    }

    [Test]
    public async Task DrainQuietly_returns_the_capture_failure_instead_of_throwing()
    {
        var failed = Task.FromException(new IOException("pipe closed"));

        Assert.That(await SecuritySandboxRunner.DrainQuietlyAsync(failed), Is.InstanceOf<IOException>());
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

    [TestCase("http://127.0.0.1:10001/items", "127.0.0.1:10001")]
    [TestCase("http://localhost:10002/", "localhost:10002")]
    [TestCase("http://[::1]:10003/a", "[::1]:10003")]
    public void PermittedAuthority_pins_the_guard_to_the_validated_target_authority(string target, string expected)
    {
        var invocation = new SecurityToolInvocation("security_sql_inject", "sqlmap", [], TimeSpan.FromSeconds(5), target);

        Assert.That(SecuritySandboxRunner.PermittedAuthority(invocation), Is.EqualTo(expected));
    }

    [Test]
    public void SecurityRoot_exposes_the_directory_the_runner_confines_prepared_data_to()
    {
        Assert.That(new SecuritySandboxRunner(_root).SecurityRoot, Is.EqualTo(_root));
    }

    [Test]
    public async Task ExecuteAsync_returns_the_exit_code_and_output_of_a_tool_that_finishes()
    {
        var invocation = new SecurityToolInvocation(
            "security_port_scan", "nmap", [], TimeSpan.FromMinutes(1), "http://127.0.0.1:10001/");
        var startInfo = SecuritySandboxRunner.BuildStartInfo("/bin/sh", ["-c", "echo scanned"]);

        var outcome = await SecuritySandboxRunner.ExecuteAsync(invocation, startInfo, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Started, Is.True);
            Assert.That(outcome.ExitCode, Is.Zero);
            Assert.That(outcome.Output, Does.Contain("scanned"));
            Assert.That(outcome.Error, Is.Null);
        });
    }

    [Test]
    public void ExecuteAsync_reports_a_clear_failure_when_the_binary_cannot_be_started()
    {
        var invocation = new SecurityToolInvocation(
            "security_port_scan", "nmap", [], TimeSpan.FromMinutes(1), "http://127.0.0.1:10001/");
        var startInfo = SecuritySandboxRunner.BuildStartInfo("/nonexistent/agent-up-nmap", ["-p", "10000"]);

        var outcome = SecuritySandboxRunner.ExecuteAsync(invocation, startInfo, CancellationToken.None).GetAwaiter().GetResult();

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Started, Is.False);
            Assert.That(outcome.Error, Does.Contain("did not start"));
        });
    }

    [Test]
    public async Task RunAsync_routes_sqlmap_through_a_redirect_guard_even_when_the_tool_cannot_be_launched()
    {
        var invocation = new SecurityToolInvocation(
            "security_sql_inject", "sqlmap", ["--batch"], TimeSpan.FromSeconds(10), "http://127.0.0.1:10001/items");

        string? failure = null;
        SecurityToolOutcome? outcome = null;
        try
        {
            outcome = await new SecuritySandboxRunner(_root).RunAsync(invocation, CancellationToken.None);
        }
        catch (InvalidOperationException ex)
        {
            failure = ex.Message;
        }

        Assert.Multiple(() =>
        {
            Assert.That((failure ?? outcome?.Error ?? outcome?.Output ?? "started"), Does.Contain("sqlmap"));
            Assert.That(outcome?.ExitCode ?? 1, Is.Not.Zero, "sqlmap against nothing should not report success");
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
    [CancelAfter(90_000)]
    public async Task ExecuteAsync_terminates_a_running_tool_and_proves_the_process_is_gone_when_the_caller_cancels()
    {
        Directory.CreateDirectory(_root);
        var pidFile = Path.Join(_root, "cancelled.pid");
        var invocation = new SecurityToolInvocation(
            "security_port_scan", "nmap", [], TimeSpan.FromMinutes(1), "http://127.0.0.1:10001/");
        var startInfo = SecuritySandboxRunner.BuildStartInfo(
            "/bin/sh", ["-c", $"echo $$ > '{pidFile}'; exec sleep 30"]);
        using var cancellation = new CancellationTokenSource();

        var run = SecuritySandboxRunner.ExecuteAsync(invocation, startInfo, cancellation.Token);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        string? pidText = null;
        while (DateTime.UtcNow < deadline && string.IsNullOrWhiteSpace(pidText = TryRead(pidFile)))
            await Task.Delay(25);
        cancellation.Cancel();
        var outcome = await run;
        var stopped = await ProcessStoppedAsync(int.Parse(pidText!.Trim()));

        Assert.Multiple(() =>
        {
            Assert.That(pidText, Is.Not.Null.And.Not.Empty);
            Assert.That(outcome.Started, Is.True);
            Assert.That(outcome.ExitCode, Is.Null);
            Assert.That(outcome.TimedOut, Is.False);
            Assert.That(outcome.Error, Does.Contain("cancelled"));
            Assert.That(outcome.Target, Is.EqualTo("http://127.0.0.1:10001/"));
            Assert.That(stopped, Is.True, "the tool outlived its cancellation");
        });
    }

    [Test]
    public async Task DrainedAsync_gives_up_within_the_grace_period_when_a_capture_still_holds_the_pipe()
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var drained = await SecuritySandboxRunner.DrainedAsync(
            Task.CompletedTask, Task.Delay(TimeSpan.FromSeconds(30)));

        Assert.Multiple(() =>
        {
            Assert.That(drained, Is.False);
            Assert.That(System.Diagnostics.Stopwatch.GetElapsedTime(started), Is.LessThan(TimeSpan.FromSeconds(15)));
        });
    }

    [Test]
    public async Task DrainedAsync_awaits_a_capture_that_finishes_inside_the_grace_period()
    {
        Assert.That(await SecuritySandboxRunner.DrainedAsync(Task.CompletedTask, Task.Delay(50)), Is.True);
    }

    [Test]
    public void SandboxArguments_binds_no_directory_reached_only_through_dotdot()
    {
        var outside = Path.Join(_root + ".outside", "secret.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "x");
        var sneaky = Path.Join(_root, "main", "..", "..", Path.GetFileName(_root) + ".outside", "secret.txt");
        var runner = new SecuritySandboxRunner(_root);
        var invocation = new SecurityToolInvocation(
            "security_credential_brute", "hydra", [sneaky], TimeSpan.FromSeconds(10));

        var arguments = runner.SandboxArguments(invocation, "/nix/store/x/hydra");

        var binds = new List<string>();
        for (var i = 0; i + 2 < arguments.Count; i++)
        {
            if (arguments[i] == "--ro-bind")
                binds.Add(arguments[i + 1]);
        }

        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(sneaky), Is.True);
            Assert.That(binds, Does.Not.Contain(Path.GetDirectoryName(outside)));
            Assert.That(binds, Has.None.StartsWith(_root));
        });
    }

    private static string? TryRead(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static async Task<bool> ProcessStoppedAsync(int pid)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (System.Diagnostics.Process.GetProcessById(pid).HasExited)
                    return true;
            }
            catch (ArgumentException)
            {
                return true;
            }

            await Task.Delay(25);
        }

        return false;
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
