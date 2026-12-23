using System.Text.Json;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Providers;

/// <summary>
/// Matches an ACP permission request against declared workspace rules. An unmatched request
/// returns null so the loop can stop as <c>blocked:policy</c> rather than hanging or denying.
/// </summary>
public sealed class DeclaredPermissionPolicy(IReadOnlyList<PermissionRule> rules) : IAgentPermissionPolicy
{
    public IReadOnlyList<PermissionRule> Rules { get; } = rules;

    public PermissionDecision? Decide(JsonElement request)
    {
        var kind = Classify(request);
        var path = ReadPath(request);
        var command = ReadCommand(request);
        var rule = Rules.FirstOrDefault(item => Matches(item, kind, path, command));
        if (rule is null || !rule.Allow)
            return null;
        var option = PreferredAllowOption(request);
        return string.IsNullOrWhiteSpace(option) ? null : new PermissionDecision(option, rule.Id);
    }

    internal static PermissionRuleKind Classify(JsonElement request)
    {
        // A call that carries a command runs it, whatever kind or title the agent gave it. OpenCode
        // titles its shell call with the command, so "rm README.md" would otherwise match "read".
        if (HasCommand(request))
            return PermissionRuleKind.Execute;
        var title = ReadTitle(request);
        var kind = ReadToolKind(request);
        // ACP's fetch kind is reaching something over the network. An in-process agent sends
        // every host tool call as fetch, so it must win over a tool title that mentions reading.
        if (kind.Equals("fetch", StringComparison.OrdinalIgnoreCase))
            return PermissionRuleKind.Network;
        // A change is a change even when its title is a file such as README.md.
        if (kind.ToLowerInvariant() is "edit" or "delete" or "move")
            return PermissionRuleKind.WorktreeWrite;
        if (kind.Contains("read", StringComparison.OrdinalIgnoreCase)
            || title.Contains("read", StringComparison.OrdinalIgnoreCase))
            return PermissionRuleKind.WorktreeRead;
        if (kind.Contains("network", StringComparison.OrdinalIgnoreCase)
            || title.Contains("fetch", StringComparison.OrdinalIgnoreCase)
            || title.Contains("http", StringComparison.OrdinalIgnoreCase))
            return PermissionRuleKind.Network;
        if (kind.Contains("execute", StringComparison.OrdinalIgnoreCase)
            || kind.Contains("command", StringComparison.OrdinalIgnoreCase)
            || title.Contains("bash", StringComparison.OrdinalIgnoreCase)
            || title.Contains("shell", StringComparison.OrdinalIgnoreCase)
            || title.Contains("terminal", StringComparison.OrdinalIgnoreCase))
            return PermissionRuleKind.Execute;
        return PermissionRuleKind.WorktreeWrite;
    }

    private static bool Matches(PermissionRule rule, PermissionRuleKind kind, string path, string command)
    {
        if (rule.Kind != kind)
            return false;
        if (string.IsNullOrWhiteSpace(rule.Scope))
            return true;
        return kind switch
        {
            PermissionRuleKind.WorktreeWrite or PermissionRuleKind.WorktreeRead =>
                path.StartsWith(rule.Scope, StringComparison.Ordinal)
                || path.Contains(rule.Scope, StringComparison.Ordinal),
            PermissionRuleKind.Execute =>
                string.Equals(command, rule.Scope, StringComparison.Ordinal)
                || (command.StartsWith(rule.Scope + " ", StringComparison.Ordinal) && IsSingleCommand(command)),
            _ => true
        };
    }

    /// <summary>
    /// A scope names one command. With shell control characters the text can hold another one:
    /// <c>git status; rm -rf src</c> starts with <c>git</c> too.
    /// </summary>
    private static bool IsSingleCommand(string command) => command.IndexOfAny(ShellControl) < 0;

    private static readonly char[] ShellControl = [';', '&', '|', '`', '$', '(', ')', '<', '>', '\n', '\r'];

    /// <summary>
    /// The option that allows this one call. ACP names it by kind; an allow-always option is never
    /// chosen, because the agent would then stop asking and the policy would stop deciding.
    /// </summary>
    private static string? PreferredAllowOption(JsonElement request)
    {
        if (!request.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
            return null;
        var offered = options.EnumerateArray()
            .Select(option => (Id: Text(option, "optionId"), Kind: Text(option, "kind")))
            .Where(option => !string.IsNullOrWhiteSpace(option.Id)
                             && !option.Kind.Equals("allow_always", StringComparison.OrdinalIgnoreCase)
                             && !option.Kind.StartsWith("reject", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return offered.FirstOrDefault(option => option.Kind.Equals("allow_once", StringComparison.OrdinalIgnoreCase)).Id
               ?? offered.FirstOrDefault(option => option.Id.Contains("allow", StringComparison.OrdinalIgnoreCase)).Id
               ?? offered.FirstOrDefault().Id;
    }

    private static string Text(JsonElement option, string name) =>
        option.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static string ReadTitle(JsonElement request)
    {
        if (request.TryGetProperty("toolCall", out var tool) && tool.TryGetProperty("title", out var title))
            return title.GetString() ?? "";
        return "";
    }

    private static string ReadToolKind(JsonElement request)
    {
        if (request.TryGetProperty("toolCall", out var tool) && tool.TryGetProperty("kind", out var kind))
            return kind.GetString() ?? "";
        return "";
    }

    private static string ReadPath(JsonElement request)
    {
        if (request.TryGetProperty("toolCall", out var tool)
            && tool.TryGetProperty("locations", out var locations)
            && locations.ValueKind == JsonValueKind.Array)
        {
            foreach (var location in locations.EnumerateArray())
            {
                if (location.ValueKind == JsonValueKind.String)
                    return location.GetString() ?? "";
                if (location.TryGetProperty("path", out var path))
                    return path.GetString() ?? "";
            }
        }

        return "";
    }

    /// <summary>
    /// The command a request runs. ACP agents put it in the tool call's <c>rawInput</c> (OpenCode,
    /// Claude Code), some at the top of the tool call; the title is only a fallback, because agents
    /// title a command call with the tool's name as often as with the command.
    /// </summary>
    private static bool HasCommand(JsonElement request) =>
        request.TryGetProperty("toolCall", out var tool) && tool.ValueKind == JsonValueKind.Object
        && ((tool.TryGetProperty("rawInput", out var raw) && raw.ValueKind == JsonValueKind.Object
                && raw.TryGetProperty("command", out var rawCommand) && rawCommand.ValueKind == JsonValueKind.String)
            || (tool.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String));

    private static string ReadCommand(JsonElement request)
    {
        if (!request.TryGetProperty("toolCall", out var tool) || tool.ValueKind != JsonValueKind.Object)
            return ReadTitle(request);
        if (tool.TryGetProperty("rawInput", out var raw) && raw.ValueKind == JsonValueKind.Object
            && raw.TryGetProperty("command", out var rawCommand) && rawCommand.ValueKind == JsonValueKind.String)
            return rawCommand.GetString() ?? "";
        if (tool.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String)
            return command.GetString() ?? "";
        return ReadTitle(request);
    }
}
