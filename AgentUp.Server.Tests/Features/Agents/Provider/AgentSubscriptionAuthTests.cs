using AgentUp.Server.Features.Agents.DTOs;
using AgentUp.Server.Features.Agents.Providers;

namespace AgentUp.Server.Tests.Features.Agents.Provider;

[TestFixture]
public sealed class AgentSubscriptionAuthTests
{
    [Test]
    public void KeepSubscription_dropsApiKeyMethodsWithoutTreatingChatGptAsAKey()
    {
        var auth = new AgentSubscriptionAuth();
        var kept = auth.KeepSubscription([
            new AgentAuthMethodDto("chatgpt", "ChatGPT", "subscription"),
            new AgentAuthMethodDto("api-key", "API Key", "token")
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(kept.Select(method => method.Id), Is.EqualTo(new[] { "chatgpt" }));
            Assert.That(auth.IsApiKeyMethod("chatgpt", "ChatGPT"), Is.False);
            Assert.That(auth.IsApiKeyMethod("api-key", "API Key"), Is.True);
        });
    }

    [Test]
    public void Defaults_describeSubscriptionLoginForEachAgent()
    {
        var auth = new AgentSubscriptionAuth();

        Assert.Multiple(() =>
        {
            Assert.That(auth.Defaults("codex").Single().Id, Is.EqualTo("chatgpt"));
            Assert.That(auth.Defaults("cursor").Single().Id, Is.EqualTo("cursor_login"));
            Assert.That(auth.Defaults("claude").Single().Name, Is.EqualTo("Claude Pro"));
            Assert.That(auth.Defaults("unknown"), Is.Empty);
            Assert.That(auth.LooksLikeAuthenticationFailure("Authentication required."), Is.True);
            Assert.That(auth.LooksLikeAuthenticationFailure("spawn failed"), Is.False);
        });
    }

    [Test]
    public void ExpectedAuthenticationRequired_isTheAcpNoticeNotAFailedSession()
    {
        var auth = new AgentSubscriptionAuth();

        Assert.Multiple(() =>
        {
            Assert.That(auth.IsExpectedAuthenticationRequired("Authentication required."), Is.True);
            Assert.That(auth.IsExpectedAuthenticationRequired("""{"code":-32000,"message":"Authentication required"}"""), Is.True);
            Assert.That(auth.IsExpectedAuthenticationRequired("spawn failed"), Is.False);
            Assert.That(auth.RequiresCapturedOauthToken(new AgentLoginChallengeDto(
                "https://claude.ai/oauth/authorize", null, "Paste the code", AgentLoginTransport.Code, true)), Is.True);
            Assert.That(auth.RequiresCapturedOauthToken(new AgentLoginChallengeDto(
                "https://auth.openai.com/device", "ABCD-EFGHI", "Enter this code", AgentLoginTransport.Code)), Is.False);
        });
    }

    [TestCase("Authentication required: provider authentication required (ACP error -32000)", false, "The model endpoint refused OpenCode's credential. Check the endpoint and token in OpenCode's settings.")]
    [TestCase("Authentication required (ACP error -32000)", true, "Authentication required (ACP error -32000)")]
    [TestCase("Internal error: overloaded (ACP error -32603)", false, "Internal error: overloaded (ACP error -32603)")]
    public void PromptFailure_sendsAnAgentWithoutASignInToItsSettings(string message, bool hasSignIn, string expected) =>
        Assert.That(new AgentSubscriptionAuth().PromptFailure(message, "OpenCode", hasSignIn), Is.EqualTo(expected));
}
