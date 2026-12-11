using System.Text.Json;
using AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Providers;

namespace AgentUp.Capabilities.Opencode.Tests.Features.OpencodeCapability.Provider;

[TestFixture]
public sealed class OpencodeConfigProviderTests
{
    [TestCase(32768, null, "context", 32768, "output")]
    [TestCase(null, 4096, "output", 4096, "context")]
    public void Write_preserves_unspecified_model_limits(int? context, int? output, string supplied, int expected, string omitted)
    {
        var config = JsonDocument.Parse(new OpencodeConfigProvider().Write("http://localhost", "model", false, context, output)).RootElement;
        var limits = config.GetProperty("provider").GetProperty("agent-up").GetProperty("models").GetProperty("model").GetProperty("limit");
        Assert.That(limits.GetProperty(supplied).GetInt32(), Is.EqualTo(expected));
        Assert.That(limits.TryGetProperty(omitted, out _), Is.False);
        Assert.That(limits.TryGetProperty("input", out _), Is.False);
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
        var limits = config.GetProperty("provider").GetProperty("agent-up").GetProperty("models").GetProperty("model").GetProperty("limit");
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
        var provider = config.GetProperty("provider").GetProperty("agent-up");

        Assert.That(provider.GetProperty("npm").GetString(), Is.EqualTo("@ai-sdk/openai-compatible"));
        Assert.That(provider.GetProperty("models").TryGetProperty("llama3", out _), Is.True);
    }
}
