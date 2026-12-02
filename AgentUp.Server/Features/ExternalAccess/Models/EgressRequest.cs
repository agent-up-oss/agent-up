namespace AgentUp.Server.Features.ExternalAccess.Models;

/// <summary>
/// One request a client sent to the egress proxy: where it wants to go, and for plain HTTP the
/// head to send upstream in origin form. A tunnel carries no head; the bytes after it are the
/// client's own TLS stream.
/// </summary>
public sealed record EgressRequest(string Host, int Port, bool Tunnel, byte[] UpstreamHead);
