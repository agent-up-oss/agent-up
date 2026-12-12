using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Features.Agents.Unit;

public sealed class TaskSourceHostTests
{
    [TestCase(null, null, "https://github.com/acme/widgets/issues/7", "https://github.com", true)]
    [TestCase(null, null, "https://user:password@github.com/acme/widgets/issues/7", "https://github.com", true)]
    [TestCase("github", "https://github.com", "", "https://github.com/", true)]
    [TestCase("forgejo", "https://github.com", "", "https://github.com", false)]
    [TestCase("github", "https://other.example.test", "", "https://github.com", false)]
    [TestCase(null, null, "not-a-url", "https://github.com", false)]
    [TestCase(null, null, "https://github.com/7", null, false)]
    [TestCase(null, null, "file:///tmp/task", "https://github.com", false)]
    public void Host_matching_uses_the_module_and_origin_with_a_safe_legacy_url_fallback(string? module, string? origin, string url, string? endpoint, bool expected)
    {
        var task = new QueuedTask("7", "acme", "widgets", 7, "Task", "", url, DateTimeOffset.UnixEpoch,
            SourceModuleId: module, SourceOrigin: origin);
        Assert.That(TaskSourceHost.Matches(task, "github", endpoint), Is.EqualTo(expected));
    }
}
