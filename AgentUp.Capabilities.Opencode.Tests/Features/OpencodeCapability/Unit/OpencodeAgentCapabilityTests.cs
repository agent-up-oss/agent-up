using System.Text.Json;
using AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Providers;
using AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Services;

namespace AgentUp.Capabilities.Opencode.Tests.Features.OpencodeCapability.Unit;

[TestFixture]
public sealed class OpencodeAgentCapabilityTests
{
    [TestCase("bad", "8192")]
    [TestCase("32768", "")]
    [TestCase("", "8192")]
    [TestCase("1024", "1024")]
    public void Settings_validation_reports_invalid_limits_without_launching(string context, string output)
    {
        var settings = Configured();
        settings["contextWindow"] = context;
        settings["outputTokens"] = output;
        Assert.That(new OpencodeAgentCapability().ValidateSettings(settings), Has.Count.EqualTo(1));
    }

    [Test]
    public void Launch_reserves_output_tokens_within_the_configured_context_window()
    {
        var settings = Configured();
        settings["contextWindow"] = "32768";
        settings["outputTokens"] = "8192";
        var configuration = Config(new OpencodeAgentCapability().Launch(settings).Environment!);
        var limits = Provider(configuration).GetProperty("models").GetProperty(settings["model"]).GetProperty("limit");

        Assert.That(limits.GetProperty("context").GetInt32(), Is.EqualTo(32768));
        Assert.That(limits.GetProperty("input").GetInt32(), Is.EqualTo(24576));
        Assert.That(limits.GetProperty("output").GetInt32(), Is.EqualTo(8192));
    }

    [TestCase("contextWindow", "invalid")]
    [TestCase("outputTokens", "0")]
    [TestCase("outputTokens", "-1")]
    public void Launch_refuses_invalid_token_limits(string setting, string value)
    {
        var settings = Configured();
        settings[setting] = value;

        Assert.Throws<InvalidOperationException>(() => new OpencodeAgentCapability().Launch(settings));
    }

    [Test]
    public void Launch_starts_opencode_serving_acp_over_stdio()
    {
        var launch = new OpencodeAgentCapability().Launch(Configured());

        Assert.That(launch.FileName, Is.EqualTo("opencode"));
        Assert.That(launch.Arguments, Is.EqualTo(new[] { "acp" }));
        Assert.That(launch.NixPackage, Is.EqualTo("opencode"));
    }

    [Test]
    public void Launch_points_opencode_at_the_configured_endpoint_and_model()
    {
        var config = Config(new OpencodeAgentCapability().Launch(Configured()).Environment!);

        Assert.That(config.GetProperty("model").GetString(), Is.EqualTo("agent-up/qwen2.5-coder:7b"));
        Assert.That(Provider(config).GetProperty("settings").GetProperty("baseURL").GetString(), Is.EqualTo("http://localhost:11434/v1"));
    }

    [Test]
    public void Launch_passes_the_token_by_variable_and_keeps_it_out_of_the_configuration()
    {
        var environment = new OpencodeAgentCapability().Launch(Configured(token: "sk-secret")).Environment!;

        Assert.That(environment[OpencodeConfigProvider.TokenVariable], Is.EqualTo("sk-secret"));
        Assert.That(environment[OpencodeConfigProvider.ConfigVariable], Does.Not.Contain("sk-secret"));
        Assert.That(environment[OpencodeConfigProvider.ConfigVariable], Does.Contain("{env:AGENT_UP_OPENCODE_API_KEY}"));
    }

    [Test]
    public void Launch_without_a_token_sends_no_api_key()
    {
        var environment = new OpencodeAgentCapability().Launch(Configured()).Environment!;

        Assert.That(environment.ContainsKey(OpencodeConfigProvider.TokenVariable), Is.False);
        Assert.That(Provider(Config(environment)).GetProperty("settings").TryGetProperty("apiKey", out _), Is.False);
    }

    [Test]
    public void Launch_asks_before_edits_and_commands_so_a_permission_policy_governs_them()
    {
        var rules = Config(new OpencodeAgentCapability().Launch(Configured()).Environment!).GetProperty("permissions").EnumerateArray()
            .Where(rule => rule.GetProperty("effect").GetString() == "ask" && rule.GetProperty("resource").GetString() == "*")
            .Select(rule => rule.GetProperty("action").GetString());

        Assert.That(rules, Is.EqualTo(new[] { "edit", "shell", "external_directory" }));
    }

    [Test]
    public void Launch_ignores_the_repositorys_own_opencode_configuration()
    {
        var environment = new OpencodeAgentCapability().Launch(Configured()).Environment!;

        Assert.That(environment["OPENCODE_CONFIG_PROJECT_DISABLE"], Is.EqualTo("1"));
        Assert.That(environment["OPENCODE_DISABLE_AUTOUPDATE"], Is.EqualTo("1"));
    }

    [Test]
    public void Nix_delivers_the_pinned_release_by_content_hash()
    {
        var expression = new OpencodeAgentCapability().NixPackages.Single().Expression!;

        Assert.That(expression, Does.StartWith("(").And.EndsWith(")"), "that is what tells a package expression from an attribute");
        Assert.That(expression, Does.Contain($"version = \"{OpencodeNixPackageProvider.Version}\""));
        Assert.That(expression.Split("hash = \"sha512-").Length - 1, Is.EqualTo(4), "one hash per supported system");
    }

    [Test]
    public void Endpoint_and_model_are_required_and_the_token_is_a_secret()
    {
        var settings = new OpencodeAgentCapability().Settings;

        Assert.That(settings.Where(spec => spec.Required).Select(spec => spec.Key), Is.EquivalentTo(new[] { "endpoint", "model" }));
        Assert.That(settings.Single(spec => spec.Key == "token").Kind, Is.EqualTo("secret"));
    }

    [Test]
    public void Opencode_needs_no_sign_in_and_asks_for_permission()
    {
        var agent = new OpencodeAgentCapability();

        Assert.That(agent.Login, Is.Null);
        Assert.That(agent.SupportsPermissionRequests, Is.True);
        Assert.That(agent.Software.Single().DeliveredByNix, Is.True);
    }

    private static Dictionary<string, string> Configured(string? token = null)
    {
        var settings = new Dictionary<string, string>
        {
            [OpencodeAgentCapability.EndpointKey] = "http://localhost:11434",
            [OpencodeAgentCapability.ModelKey] = "qwen2.5-coder:7b"
        };
        if (token is not null)
            settings[OpencodeAgentCapability.TokenKey] = token;
        return settings;
    }

    private static JsonElement Config(IReadOnlyDictionary<string, string> environment)
        => JsonDocument.Parse(environment[OpencodeConfigProvider.ConfigVariable]).RootElement;

    private static JsonElement Provider(JsonElement config)
        => config.GetProperty("providers").GetProperty(OpencodeConfigProvider.ProviderId);
}
