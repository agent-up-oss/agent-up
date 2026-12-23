using AgentUp.Server.Features.Agents.Providers;

namespace AgentUp.Server.Tests.Features.Agents.Provider;

/// <summary>A stand-in <c>nix-shell</c>; the real one runs in <c>OpencodeSandboxE2ETests</c>.</summary>
[TestFixture]
public sealed class AgentNixShellProviderTests
{
    [Test]
    public async Task ResolveAsync_keepsOnlyWhatTheShellSetsAndRunsNixOnce()
    {
        using var nix = new FakeNix("""
            echo run >> "$(dirname "$0")/runs"
            printf 'PATH=/tools:%s\0DOTNET_ROOT=/sdk\0AGENTUP_ADMIN_PASSWORD=secret\0MULTI=a\nPATH=b\0' "$PATH"
            """);
        var shells = new AgentNixShellProvider(nix.Executable);

        var first = await shells.ResolveAsync(nix.Shell, "/usr/bin:/bin", CancellationToken.None);
        await shells.ResolveAsync(nix.Shell, "/usr/bin:/bin", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(first["PATH"], Is.EqualTo("/tools:/usr/bin:/bin"));
            Assert.That(first.Keys, Is.EquivalentTo(new[] { "PATH", "DOTNET_ROOT" }));
            Assert.That(nix.Runs, Is.EqualTo(1));
        });
    }

    [TestCase("PATH")]
    [TestCase("LD_LIBRARY_PATH")]
    public async Task ResolveAsync_runsNixAgainWhenTheStorePathWasCollected(string variable)
    {
        using var nix = new FakeNix($"""
            echo run >> "$(dirname "$0")/runs"
            printf '{variable}=/nix/store/collected-package/bin\0'
            """);
        var shells = new AgentNixShellProvider(nix.Executable);

        await shells.ResolveAsync(nix.Shell, null, CancellationToken.None);
        await shells.ResolveAsync(nix.Shell, null, CancellationToken.None);

        Assert.That(nix.Runs, Is.EqualTo(2));
    }

    [Test]
    public async Task ResolveAsync_reportsWhatNixSaid()
    {
        using var nix = new FakeNix("echo 'hash mismatch' >&2; exit 1");

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new AgentNixShellProvider(nix.Executable).ResolveAsync(nix.Shell, null, CancellationToken.None));

        Assert.That(failed!.Message, Does.Contain("hash mismatch"));
    }

    [Test]
    public async Task ResolveAsync_reportsAMissingNix()
    {
        using var nix = new FakeNix("true");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new AgentNixShellProvider("/no/such/nix-shell").ResolveAsync(nix.Shell, null, CancellationToken.None));
    }

    [Test]
    public async Task ResolveAsync_stopsNixWhenTheCallerGivesUp()
    {
        using var nix = new FakeNix("exec sleep 60");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.CatchAsync<OperationCanceledException>(
            () => new AgentNixShellProvider(nix.Executable).ResolveAsync(nix.Shell, null, cancel.Token));
    }

    private sealed class FakeNix : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("fake-nix-").FullName;

        public FakeNix(string script)
        {
            File.WriteAllText(Shell, "{ }");
            File.WriteAllText(Executable, "#!/bin/sh\n" + script + "\n");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(Executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        public string Shell => Path.Join(_root, "default.nix");
        public string Executable => Path.Join(_root, "nix-shell");
        public int Runs => File.ReadAllLines(Path.Join(_root, "runs")).Length;

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
