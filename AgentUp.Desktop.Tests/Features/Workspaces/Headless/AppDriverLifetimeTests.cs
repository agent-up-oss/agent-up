using AgentUp.Desktop.Tests.Support;
using Avalonia.Headless.NUnit;

namespace AgentUp.Desktop.Tests.Features.Workspaces.Headless;

public sealed class AppDriverLifetimeTests
{
    [AvaloniaTest]
    public async Task Cleanup_closes_every_window_launched_by_the_test()
    {
        var first = await AppDriver.LaunchEmptyAsync();
        var second = await AppDriver.LaunchEmptyAsync();

        AppDriver.CloseWindows();

        Assert.Multiple(() =>
        {
            Assert.That(first.Window.IsVisible, Is.False);
            Assert.That(second.Window.IsVisible, Is.False);
        });
    }
}
