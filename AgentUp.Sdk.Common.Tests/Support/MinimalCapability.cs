using AgentUp.Sdk.Common;

namespace AgentUp.Sdk.Common.Tests.Support;

internal sealed class MinimalCapability : ICapability
{
    public CapabilityIdentity Identity { get; } = new("test", "1.0.0", "Test", "tests");
    public string Kind => CapabilityKind.Agent;
    public IReadOnlyList<CapabilitySoftware> Software => [];
    public IReadOnlyList<CapabilitySettingSpec> Settings => [];
}
