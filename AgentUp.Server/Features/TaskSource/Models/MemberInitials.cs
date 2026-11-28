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
        // The first text element, not the first UTF-16 unit, so a name outside the BMP keeps its letter.
        static string First(string part) => System.Globalization.StringInfo.GetNextTextElement(part).ToUpperInvariant();
        return parts.Length switch
        {
            0 => "",
            1 => First(parts[0]),
            _ => First(parts[0]) + First(parts[1]),
        };
    }
}
