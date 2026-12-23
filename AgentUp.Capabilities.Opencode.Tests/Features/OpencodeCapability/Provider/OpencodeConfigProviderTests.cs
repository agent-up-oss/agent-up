using System.Text.Json;
using AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Providers;

namespace AgentUp.Capabilities.Opencode.Tests.Features.OpencodeCapability.Provider;

[TestFixture]
public sealed class OpencodeConfigProviderTests
{
    [TestCase(32768, null)]
    [TestCase(null, 4096)]
    public void Write_requires_both_model_limits(int? context, int? output)
    {
        Assert.Throws<InvalidOperationException>(() => new OpencodeConfigProvider().Write("http://localhost", "model", false, context, output));
    }

    [TestCase(null, 0)]
    [TestCase(1024, -1)]
    [TestCase(-1, null)]
    public void Write_refuses_nonpositive_individual_limits(int? context, int? output)
    {
        Assert.Throws<InvalidOperationException>(() => new OpencodeConfigProvider().Write("http://localhost", "model", false, context, output));
    }

    [Test]
    public void Write_reserves_output_separately_from_the_model_input_budget()
    {
        var config = JsonDocument.Parse(new OpencodeConfigProvider().Write("http://localhost", "model", false, 131072, 32768)).RootElement;
        var limits = config.GetProperty("providers").GetProperty("agent-up").GetProperty("models").GetProperty("model").GetProperty("limit");
        Assert.That(limits.GetProperty("input").GetInt32(), Is.EqualTo(98304));
        Assert.That(limits.GetProperty("output").GetInt32(), Is.EqualTo(32768));
    }

    [TestCase(0, 1)]
    [TestCase(1024, 1024)]
    [TestCase(1024, 2048)]
    public void Write_refuses_impossible_token_budgets(int context, int output)
    {
        Assert.Throws<InvalidOperationException>(() => new OpencodeConfigProvider().Write("http://localhost", "model", false, context, output));
    }

    [TestCase("http://localhost:11434", "http://localhost:11434/v1")]
    [TestCase("http://localhost:11434/", "http://localhost:11434/v1")]
    [TestCase("https://ollama.example.test/v1", "https://ollama.example.test/v1")]
    [TestCase("https://gateway.example.test/ollama/v1/", "https://gateway.example.test/ollama/v1")]
    public void BaseUrl_adds_the_openai_compatible_path_only_to_a_bare_host(string endpoint, string expected)
    {
        Assert.That(OpencodeConfigProvider.BaseUrl(endpoint), Is.EqualTo(expected));
    }

    [Test]
    public void Write_uses_the_openai_compatible_provider_package()
    {
        var config = JsonDocument.Parse(new OpencodeConfigProvider().Write("http://localhost:11434", "llama3", hasToken: false)).RootElement;
        var provider = config.GetProperty("providers").GetProperty("agent-up");

        Assert.That(provider.GetProperty("package").GetString(), Is.EqualTo("aisdk:@ai-sdk/openai-compatible"));
        Assert.That(provider.GetProperty("models").TryGetProperty("llama3", out _), Is.True);
    }

    [Test]
    public void Write_refuses_every_tool_provider_and_mcp_server_it_does_not_name()
    {
        var config = JsonDocument.Parse(new OpencodeConfigProvider().Write("http://localhost:11434", "llama3", hasToken: false)).RootElement;
        var policies = Rules(config, "policies");

        Assert.Multiple(() =>
        {
            Assert.That(Rules(config, "permissions")[0], Is.EqualTo("* * deny"), "the last match wins, so the refusal comes first");
            Assert.That(policies, Does.Contain("provider.use agent-up allow").And.Contain("mcp.use agent-up-* allow"));
            Assert.That(policies.Where(rule => rule.EndsWith(" * deny", StringComparison.Ordinal)),
                Is.EqualTo(new[] { "provider.use * deny", "mcp.use * deny", "tool.use * deny" }));
            Assert.That(policies, Has.None.Contains("webfetch").And.None.Contains("automation"));
        });
    }

    [Test]
    public void Write_starts_no_repository_code_in_the_background()
    {
        var config = JsonDocument.Parse(new OpencodeConfigProvider().Write("http://localhost:11434", "llama3", hasToken: false)).RootElement;

        Assert.That(config.GetProperty("formatter").GetBoolean(), Is.False);
        Assert.That(config.GetProperty("lsp").GetBoolean(), Is.False);
    }

    [Test]
    public void Confine_names_the_shell_the_instructions_and_the_paths_no_answer_opens()
    {
        var written = new OpencodeConfigProvider().Write("http://localhost:11434", "llama3", hasToken: false);

        var config = JsonDocument.Parse(OpencodeConfigProvider.Confine(written, "/tools/shell", ["/clone/AGENTS.md"], ["/data/home"])).RootElement;

        Assert.Multiple(() =>
        {
            Assert.That(config.GetProperty("shell").GetString(), Is.EqualTo("/tools/shell"));
            Assert.That(config.GetProperty("instructions")[0].GetString(), Is.EqualTo("/clone/AGENTS.md"));
            Assert.That(Rules(config, "policies").TakeLast(3), Is.EqualTo(new[]
            {
                "tool.use read:/data/home* deny",
                "tool.use edit:/data/home* deny",
                "tool.use external_directory:/data/home* deny"
            }));
        });
    }

    [Test]
    public void Confine_refuses_a_configuration_that_is_not_an_object() =>
        Assert.Throws<InvalidOperationException>(() => OpencodeConfigProvider.Confine("[]", null, [], []));

    private static string[] Rules(JsonElement config, string name) =>
        config.GetProperty(name).EnumerateArray()
            .Select(rule => $"{rule.GetProperty("action").GetString()} {rule.GetProperty("resource").GetString()} {rule.GetProperty("effect").GetString()}")
            .ToArray();
}
