using System.Text.Json;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;
using AgentUp.Server.Tests.Fake;
using AgentUp.Server.Tests.Support;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

public sealed class WorkspacePermissionPolicyTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void Revocation_changes_the_decision_even_for_an_already_attached_policy(bool changeRole)
    {
        var settings = new InMemoryAgentWorkspaceSettingsRepository();
        var current = settings.Get("author");
        settings.Save(current with { PolicyRules = [new PermissionRuleBuilder("write", PermissionRuleKind.WorktreeWrite).Build()] });
        var policy = new WorkspacePermissionPolicy(settings, "author");
        var request = JsonSerializer.SerializeToElement(new { toolCall = new { kind = "edit" }, options = new[] { new { optionId = "allow", kind = "allow_once" } } });
        Assert.That(policy.Decide(request)?.RuleId, Is.EqualTo("write"));
        settings.Save(changeRole ? settings.Get("author") with { Member = TeamMemberKind.PmReviewer }
            : settings.Get("author") with { PolicyRules = [] });
        Assert.That(policy.Decide(request), Is.Null);
    }
}
