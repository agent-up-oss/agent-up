using AgentUp.Server.Tests.Support;
using AgentUp.Server.Features.Ports.Models;
using AgentUp.Server.Features.Security.Models;
using AgentUp.Server.Features.Security.Providers;

namespace AgentUp.Server.Tests.Features.Security.Provider;

[TestFixture]
public sealed class SecurityToolCatalogTests
{
    private static readonly SecurityTarget Target = new("http", "127.0.0.1", 10001, "/items?id=1");
    private static readonly WorkspacePortRange Range = new(10000, 10099);
    private static readonly IReadOnlyDictionary<string, string> Wordlists =
        new Dictionary<string, string>
        {
            [SecurityWordlists.DirectoryList] = "/srv/security/main/wordlists/paths.txt",
            [SecurityWordlists.PasswordList] = "/srv/security/main/wordlists/passwords.txt",
            [SecurityWordlists.UserList] = "/srv/security/main/wordlists/usernames.txt"
        };

    private readonly SecurityToolCatalog _catalog = new();

    [Test]
    public void Port_scan_is_a_tcp_connect_scan_of_the_allocated_range()
    {
        var call = _catalog.Build("security_port_scan", Target, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(call.Command, Is.EqualTo("nmap"));
            Assert.That(call.Arguments, Does.Contain("-sT"));
            Assert.That(call.Arguments, Does.Contain("-p10000-10099"));
            Assert.That(call.Arguments, Does.Contain("127.0.0.1"));
            Assert.That(call.Arguments, Does.Not.Contain("-6"));
        });
    }

    [Test]
    public void Sqlmap_gets_the_long_timeout_only_for_a_deep_run()
    {
        var quick = _catalog.Build("security_sql_inject", Target, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);
        var deep = _catalog.Build("security_sql_inject", Target, Range, new SecurityRunOptionsBuilder().Deep().Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(quick.Timeout, Is.EqualTo(TimeSpan.FromSeconds(240)));
            Assert.That(deep.Timeout, Is.EqualTo(TimeSpan.FromSeconds(420)));
        });
    }

    [Test]
    public void Port_scan_of_an_ipv6_target_asks_nmap_for_the_address_family()
    {
        var loopback6 = new SecurityTarget("http", "[::1]", 10001, "/");

        var call = _catalog.Build("security_port_scan", loopback6, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(call.Arguments, Does.Contain("-6"));
            Assert.That(call.Arguments, Does.Contain("::1"));
            Assert.That(call.Arguments, Has.None.Contains("["));
        });
    }

    [Test]
    public void Fingerprint_is_whatweb_against_the_full_target_url()
    {
        var call = _catalog.Build("security_fingerprint", Target, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(call.Command, Is.EqualTo("whatweb"));
            Assert.That(call.Arguments, Does.Contain("--color=never"));
            Assert.That(call.Arguments, Does.Contain("--follow-redirect=never"));
            Assert.That(call.Arguments, Does.Contain("http://127.0.0.1:10001/items?id=1"));
        });
    }

    [Test]
    public void Directory_scan_binds_the_wordlist_and_appends_declared_extensions()
    {
        var call = _catalog.Build(
            "security_directory_scan", Target, Range, new SecurityRunOptionsBuilder().WithExtensions("php,env").Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(call.Command, Is.EqualTo("gobuster"));
            Assert.That(call.Arguments, Does.Contain("-w").And.Contain("/srv/security/main/wordlists/paths.txt"));
            Assert.That(call.Arguments, Does.Contain("-x").And.Contain("php,env"));
        });
    }

    [Test]
    public void Deep_sql_inject_dumps_tables_and_earns_the_longer_timeout()
    {
        var probe = _catalog.Build("security_sql_inject", Target, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);
        var deep = _catalog.Build("security_sql_inject", Target, Range, new SecurityRunOptionsBuilder().Deep().Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(probe.Command, Is.EqualTo("sqlmap"));
            Assert.That(probe.Arguments, Does.Contain("-u").And.Contain("http://127.0.0.1:10001/items?id=1"));
            Assert.That(probe.Arguments, Does.Not.Contain("--tables"));
            Assert.That(deep.Arguments, Does.Contain("--tables").And.Contain("--dump").And.Contain("--stop=5"));
            Assert.That(deep.Arguments, Has.None.StartsWith("--dump-limit"));
            Assert.That(deep.Timeout, Is.GreaterThan(probe.Timeout));
        });
    }

    [Test]
    public void Every_invocation_carries_the_validated_target()
    {
        var call = _catalog.Build("security_port_scan", Target, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);

        Assert.That(call.Target, Is.EqualTo("http://127.0.0.1:10001/items?id=1"));
    }

    [Test]
    public void Credential_brute_describes_the_login_form_hydra_can_attack()
    {
        var call = _catalog.Build(
            "security_credential_brute", Target, Range,
            new SecurityRunOptionsBuilder().PostingTo("login").WithFields("email", "pw").FailingWith("Nope").Build(),
            Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(call.Command, Is.EqualTo("hydra"));
            Assert.That(
                call.Arguments,
                Does.Contain("http-post-form").And.Contain("/login:email=^USER^&pw=^PASS^:F=Nope"));
            Assert.That(call.Arguments, Does.Contain("127.0.0.1"));
            Assert.That(call.Arguments, Does.Contain("-L").And.Contain("/srv/security/main/wordlists/usernames.txt"));
            Assert.That(call.Arguments, Does.Contain("-P").And.Contain("/srv/security/main/wordlists/passwords.txt"));
        });
    }

    [Test]
    public void Credential_brute_escapes_colons_hydra_would_otherwise_split_the_form_on()
    {
        var call = _catalog.Build(
            "security_credential_brute", Target, Range,
            new SecurityRunOptionsBuilder().PostingTo("/login").FailingWith("Error: Invalid").Build(),
            Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(
                call.Arguments,
                Does.Contain("/login:username=^USER^&password=^PASS^:F=Error\\: Invalid"));
            Assert.That(call.Arguments, Has.None.Contains("F=Error:"));
        });
    }

    [Test]
    public void Credential_brute_against_an_https_target_selects_the_tls_form_module()
    {
        var secure = Target with { Scheme = "https" };

        var call = _catalog.Build("security_credential_brute", secure, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(call.Arguments, Does.Contain("https-post-form"));
            Assert.That(call.Arguments, Does.Not.Contain("http-post-form"));
        });
    }

    [Test]
    public void Sql_inject_runs_batched_so_a_redirect_question_cannot_stall_or_widen_the_request()
    {
        var call = _catalog.Build("security_sql_inject", Target, Range, new SecurityRunOptionsBuilder().Build(), Wordlists);

        Assert.That(call.Arguments, Does.Contain("--batch"));
    }

    [Test]
    public void Credential_brute_with_one_named_username_drops_the_user_wordlist()
    {
        var call = _catalog.Build(
            "security_credential_brute", Target, Range, new SecurityRunOptionsBuilder().AsUser("admin").Build(), Wordlists);

        Assert.Multiple(() =>
        {
            Assert.That(call.Arguments, Does.Contain("-l").And.Contain("admin"));
            Assert.That(call.Arguments, Does.Not.Contain("-L"));
        });
    }

    [Test]
    public void A_tool_that_declared_a_wordlist_is_refused_when_it_is_missing()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => _catalog.Build(
            "security_directory_scan", Target, Range, new SecurityRunOptionsBuilder().Build(),
            new Dictionary<string, string>()));

        Assert.That(thrown!.Message, Does.Contain("paths"));
    }
}
