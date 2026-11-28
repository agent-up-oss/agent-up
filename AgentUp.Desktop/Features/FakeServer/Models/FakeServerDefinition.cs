using System.Text.Json.Nodes;

namespace AgentUp.Desktop.Features.FakeServer.Models;

public sealed class FakeServerDefinition
{
    public FakeServerDefinition(JsonNode root)
    {
        Root = root;
    }

    public JsonNode Root { get; }

    public string Id => RequiredString("id");

    public string Url => RequiredString("url");

    public string DisplayName => RequiredString("displayName");

    public JsonNode Connection => RequiredNode("connection");

    public JsonNode Authentication => RequiredNode("authentication");

    public JsonNode Entitlements => RequiredNode("entitlements");

    public JsonArray Workspaces => RequiredNode("workspaces").AsArray();

    public JsonNode? Overview => Root["overview"];

    public JsonNode? Git => Root["git"];

    /// <summary>The Harbor Shop repository every Demo workspace checks out, by path.</summary>
    public JsonObject? Files => Root["files"] as JsonObject;

    public JsonNode? Console => Root["console"];

    public JsonNode? Agents => Root["agents"];

    /// <summary>
    /// The agent turn an author plays when prompted: ACP events, each after a delay from the one
    /// before, so the Demo shows a real run's thinking, reads, edits, summaries and timings.
    /// </summary>
    public JsonArray? AgentRun => Root["agentRun"] as JsonArray;

    public JsonNode? Pages => Root["pages"];

    public JsonNode? Capabilities => Root["capabilities"];

    /// <summary>What a connected repository host reports, per workspace.</summary>
    public JsonNode? Forge => Root["forge"];

    /// <summary>The tasks picked for the agents, in the order they will be worked.</summary>
    public JsonArray TaskQueue => Root["taskQueue"]?.AsArray() ?? [];

    /// <summary>The product decisions the agents recorded, which the Train surface reads.</summary>
    public JsonArray ProductDecisions => Root["productDecisions"]?.AsArray() ?? [];

    /// <summary>The pictures behind those decisions, by evidence id.</summary>
    public JsonNode? DecisionEvidence => Root["decisionEvidence"];

    /// <summary>The open issues each workspace's repository offers, per workspace.</summary>
    public JsonNode? Issues => Root["issues"];

    /// <summary>The conversation on each issue and pull request of the Demo repository, by number.</summary>
    public JsonNode? IssueComments => Root["issueComments"];

    public FakeServerDefinition Clone()
        => new(Root.DeepClone());

    private string RequiredString(string name)
        => Root[name]?.GetValue<string>()
           ?? throw new InvalidOperationException($"The fake server definition is missing '{name}'.");

    private JsonNode RequiredNode(string name)
        => Root[name]
           ?? throw new InvalidOperationException($"The fake server definition is missing '{name}'.");
}
