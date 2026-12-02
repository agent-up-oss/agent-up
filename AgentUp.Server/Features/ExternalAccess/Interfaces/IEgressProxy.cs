namespace AgentUp.Server.Features.ExternalAccess.Interfaces;

/// <summary>A running loopback forward proxy that only lets authorized connections through.</summary>
public interface IEgressProxy : IAsyncDisposable
{
    /// <summary>The proxy's address, such as <c>http://127.0.0.1:41234</c>.</summary>
    string Address { get; }
}
