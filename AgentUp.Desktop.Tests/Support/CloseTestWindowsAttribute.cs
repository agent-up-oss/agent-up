using NUnit.Framework.Interfaces;

[assembly: AgentUp.Desktop.Tests.Support.CloseTestWindows]

namespace AgentUp.Desktop.Tests.Support;

// Avalonia's NUnit adapter runs test actions on the same dispatcher as the test.
// Keep its assembly-wide compositor, but release each test's windows and timers.
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class CloseTestWindowsAttribute : TestActionAttribute
{
    public override ActionTargets Targets => ActionTargets.Test;

    public override void AfterTest(ITest test) => AppDriver.CloseWindows();
}
