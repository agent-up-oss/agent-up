using AgentUp.Server.Features.Ports.Models;

namespace AgentUp.Server.Tests.Features.Ports.Unit;

[TestFixture]
public sealed class WorkspacePortRangeTests
{
    [TestCase(10000, true)]
    [TestCase(10042, true)]
    [TestCase(10099, true)]
    [TestCase(9999, false)]
    [TestCase(10100, false)]
    public void Contains_accepts_only_ports_inside_the_allocated_range(int port, bool expected)
    {
        Assert.That(new WorkspacePortRange(10000, 10099).Contains(port), Is.EqualTo(expected));
    }
}
