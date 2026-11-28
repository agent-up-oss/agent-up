namespace AgentUp.Server.Features.TaskSource.Models;

/// <summary>
/// The initials a round member banner shows when there is no portrait, as people expect them:
/// two words become the first letter of each, and a single word its first letter.
/// </summary>
public static class MemberInitials
{
    public static string From(string name)
    {
        var parts = name.Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "",
            1 => char.ToUpperInvariant(parts[0][0]).ToString(),
            _ => $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}",
        };
    }
}
