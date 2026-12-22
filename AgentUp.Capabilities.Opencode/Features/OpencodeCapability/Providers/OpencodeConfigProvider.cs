using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Providers;

/// <summary>
/// Writes the OpenCode configuration that points it at an Ollama-compatible endpoint. OpenCode
/// reads it from <see cref="ConfigVariable"/>, so nothing is written into the workspace. It is the
/// only configuration OpenCode reads: a repository's <c>opencode.json</c> and <c>.opencode</c>
/// directory could otherwise answer the permission requests this document turns on, and run
/// plugins inside the OpenCode process.
/// </summary>
public sealed class OpencodeConfigProvider
{
    public const string ConfigVariable = "OPENCODE_CONFIG_CONTENT";

    /// <summary>
    /// The variable that carries the token. The configuration names it through OpenCode's
    /// <c>{env:...}</c> substitution instead of holding the value, so the token never appears in
    /// a configuration document a process listing or a log line might show.
    /// </summary>
    public const string TokenVariable = "AGENT_UP_OPENCODE_API_KEY";

    public const string ProviderId = "agent-up";

    /// <summary>Tools that change nothing outside the conversation and need no question.</summary>
    private static readonly string[] Allowed = ["read", "glob", "grep", "skill", "subagent", "agent-up-*"];

    /// <summary>Tools that reach the Server as an ACP permission request, for a person or a policy to answer.</summary>
    private static readonly string[] Asked = ["edit", "shell", "external_directory"];

    /// <summary>
    /// The launch variables that hold OpenCode to this configuration: no project configuration, no
    /// other tool's prompts or skills, and no network use besides the model.
    /// </summary>
    public static IReadOnlyDictionary<string, string> IsolationEnvironment { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["OPENCODE_CONFIG_PROJECT_DISABLE"] = "1",
        ["OPENCODE_DISABLE_CLAUDE_CODE"] = "1",
        ["OPENCODE_DISABLE_AUTOUPDATE"] = "1",
        ["OPENCODE_DISABLE_MODELS_FETCH"] = "1"
    };

    public string Write(string endpoint, string model, bool hasToken, int? contextWindow = null, int? outputTokens = null)
    {
        if (contextWindow.HasValue != outputTokens.HasValue || contextWindow is <= 0 || outputTokens is <= 0 || (contextWindow is not null && outputTokens >= contextWindow))
            throw new InvalidOperationException("Set both model token limits together; they must be positive and output must be smaller than context.");
        var configuredModel = new JsonObject { ["name"] = model };
        if (contextWindow is not null || outputTokens is not null)
        {
            var limits = new JsonObject();
            if (contextWindow is { } context) limits["context"] = context;
            if (outputTokens is { } output) limits["output"] = output;
            if (contextWindow is { } window && outputTokens is { } reserve) limits["input"] = window - reserve;
            configuredModel["limit"] = limits;
        }
        var options = new JsonObject { ["baseURL"] = BaseUrl(endpoint) };
        if (hasToken)
            options["apiKey"] = "{env:" + TokenVariable + "}";

        var config = new JsonObject
        {
            ["$schema"] = "https://opencode.ai/config.json",
            ["providers"] = new JsonObject
            {
                [ProviderId] = new JsonObject
                {
                    ["package"] = "aisdk:@ai-sdk/openai-compatible",
                    ["name"] = "Agent-Up",
                    ["settings"] = options,
                    ["models"] = new JsonObject { [model] = configuredModel }
                }
            },
            ["model"] = ProviderId + "/" + model,
            ["share"] = "disabled",
            // Both start repository code, such as a formatter from node_modules, inside the
            // OpenCode process and without asking.
            ["formatter"] = false,
            ["lsp"] = false,
            ["permissions"] = Permissions(),
            ["policies"] = Policies()
        };
        return config.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>
    /// Narrows a configuration to one workspace on one host. OpenCode ignores a relative
    /// instruction path when project configuration is off, so the paths are absolute.
    /// </summary>
    /// <param name="shell">The shell OpenCode runs commands through, or null for its own choice.</param>
    /// <param name="instructions">The repository's instruction files.</param>
    /// <param name="protectedPaths">Paths no tool may open, whatever a person or a policy answers.</param>
    public static string Confine(string config, string? shell, IReadOnlyList<string> instructions, IReadOnlyList<string> protectedPaths)
    {
        if (JsonNode.Parse(config) is not JsonObject root)
            throw new InvalidOperationException("The OpenCode configuration is not a JSON object.");
        if (shell is not null)
            root["shell"] = shell;
        root["instructions"] = new JsonArray([.. instructions.Select(path => JsonValue.Create(path))]);
        var policies = root["policies"] as JsonArray ?? [];
        root["policies"] = policies;
        foreach (var path in protectedPaths)
            foreach (var action in new[] { "read", "edit", "external_directory" })
                policies.Add(Rule("tool.use", $"{action}:{path}*", "deny"));
        return root.ToJsonString();
    }

    /// <summary>The last matching rule wins, so the refusal of everything not named comes first.</summary>
    private static JsonArray Permissions() =>
    [
        Rule("*", "*", "deny"),
        .. Allowed.Select(action => Rule(action, "*", "allow")),
        Rule("read", "*.env", "ask"),
        Rule("read", "*.env.*", "ask"),
        Rule("read", "*.env.example", "allow"),
        .. Asked.Select(action => Rule(action, "*", "ask"))
    ];

    /// <summary>
    /// The same allowlist as hard limits. Policies apply after permission rules and saved
    /// approvals, so an agent definition or an "always" answer cannot widen them.
    /// </summary>
    private static JsonArray Policies() =>
    [
        Rule("provider.use", "*", "deny"),
        Rule("provider.use", ProviderId, "allow"),
        Rule("mcp.use", "*", "deny"),
        Rule("mcp.use", "agent-up-*", "allow"),
        Rule("tool.use", "*", "deny"),
        .. Allowed.Concat(Asked).Select(action => Rule("tool.use", action + ":*", "allow"))
    ];

    private static JsonObject Rule(string action, string resource, string effect) =>
        new() { ["action"] = action, ["resource"] = resource, ["effect"] = effect };

    /// <summary>
    /// The OpenAI-compatible base URL. Ollama serves it under <c>/v1</c>, so an endpoint given as
    /// a bare host gains that path; an endpoint that already names a path is used as written.
    /// </summary>
    public static string BaseUrl(string endpoint)
    {
        var trimmed = endpoint.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return trimmed;
        return uri.AbsolutePath is "" or "/" ? trimmed + "/v1" : trimmed;
    }
}
