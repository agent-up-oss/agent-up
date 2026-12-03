using System.Text.Json;

namespace AgentUp.Server.Features.ExternalAccess.Models;

/// <summary>
/// The external domains an epic manager may reach, as its branch commits them in
/// <c>agent-up.json</c> under <c>epicManager.allowedDomains</c>. Entries are exact host names:
/// no scheme, port, path, wildcard, IP address, or loopback name, so an entry can only ever widen
/// access to the one named host. Entries that break those rules are dropped and reported.
/// </summary>
public sealed record ExternalDomainAllowlist(IReadOnlyList<string> Domains, IReadOnlyList<string> Errors)
{
    public const string FileName = "agent-up.json";
    public const string Section = "epicManager";
    public const string Key = "allowedDomains";

    public static ExternalDomainAllowlist Empty { get; } = new([], []);

    public bool Allows(string host) =>
        Normalize(host) is { } normalized && Domains.Contains(normalized, StringComparer.Ordinal);

    /// <summary>Reads the allowlist from the text of an <c>agent-up.json</c>; null text is an empty list.</summary>
    public static ExternalDomainAllowlist Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Empty;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            return new([], [$"{FileName} is not valid JSON: {exception.Message}"]);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(Section, out var section))
                return Empty;
            if (section.ValueKind != JsonValueKind.Object)
                return new([], [$"'{Section}' must be an object."]);
            if (!section.TryGetProperty(Key, out var entries))
                return Empty;
            if (entries.ValueKind != JsonValueKind.Array)
                return new([], [$"'{Section}.{Key}' must be an array of host names."]);
            return Read(entries);
        }
    }

    private static ExternalDomainAllowlist Read(JsonElement entries)
    {
        var domains = new List<string>();
        var errors = new List<string>();
        foreach (var entry in entries.EnumerateArray())
        {
            var value = entry.ValueKind == JsonValueKind.String ? entry.GetString() ?? string.Empty : entry.ToString();
            var refusal = Refusal(value);
            if (refusal is not null)
            {
                errors.Add(refusal);
                continue;
            }

            var normalized = Normalize(value)!;
            if (!domains.Contains(normalized, StringComparer.Ordinal))
                domains.Add(normalized);
        }

        return new(domains, errors);
    }

    private static string? Refusal(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
            return "An allowed domain is empty.";
        if (trimmed.Contains('*', StringComparison.Ordinal))
            return $"'{value}' is a wildcard; list each host name.";
        if (trimmed.Contains("://", StringComparison.Ordinal) || trimmed.Contains('/', StringComparison.Ordinal) || trimmed.Contains(':', StringComparison.Ordinal))
            return $"'{value}' is not a bare host name; drop the scheme, port, and path.";
        if (Uri.CheckHostName(trimmed) != UriHostNameType.Dns)
            return $"'{value}' is not a DNS host name; IP addresses are not allowed.";
        var normalized = Normalize(trimmed);
        if (normalized is null)
            return $"'{value}' is not a DNS host name; IP addresses are not allowed.";
        if (!normalized.Contains('.', StringComparison.Ordinal))
            return $"'{value}' is not a fully qualified host name.";
        if (normalized.EndsWith(".localhost", StringComparison.Ordinal))
            return $"'{value}' is a loopback name; the workspace's own applications are already reachable.";
        return null;
    }

    private static string? Normalize(string host)
    {
        var trimmed = host.Trim().TrimEnd('.');
        if (trimmed.Length == 0)
            return null;
        try
        {
            return new Uri($"http://{trimmed}/").IdnHost.ToLowerInvariant();
        }
        catch (UriFormatException)
        {
            return null;
        }
    }
}
