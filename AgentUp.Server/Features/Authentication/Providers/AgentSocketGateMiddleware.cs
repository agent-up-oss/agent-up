using System.Net.Sockets;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Authentication.Interfaces;
using Microsoft.AspNetCore.Connections.Features;

namespace AgentUp.Server.Features.Authentication.Providers;

/// <summary>
/// The Unix socket mounted into an agent's sandbox is a listener of the whole Server, and the
/// Server trusts a caller on its own host: REST may need no sign-in and MCP is anonymous over
/// loopback. A caller on that socket is a sandboxed agent, so it gets two things and nothing
/// else: the model proxy, which checks its own key, and MCP with a live session credential.
/// Everything else is <c>404</c>, including the route that answers the agent's own permission
/// requests.
/// </summary>
public sealed class AgentSocketGateMiddleware(AgentMcpSessionController sessions) : IAgentSocketGateMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (!ArrivedOnAgentSocket(context) || IsAgentRequest(context.Request))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
    }

    // The listener decides this, never an address or a header: a caller can spoof a header, and
    // other connections can also lack a remote address.
    private static bool ArrivedOnAgentSocket(HttpContext context)
        => context.Features.Get<IConnectionSocketFeature>()?.Socket.LocalEndPoint is UnixDomainSocketEndPoint;

    private bool IsAgentRequest(HttpRequest request)
        => request.Path.StartsWithSegments("/api/agent-model")
           || (request.Path.StartsWithSegments("/mcp")
               && request.Headers.TryGetValue(AgentMcpSessionMiddleware.HeaderName, out var presented)
               && sessions.Resolve(presented) is not null);
}
