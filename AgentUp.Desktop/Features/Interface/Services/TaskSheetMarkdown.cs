namespace AgentUp.Desktop.Features.Interface.Services;

/// <summary>One block of an epic or issue description, as the sheet draws it.</summary>
public sealed record TaskSheetMarkdownBlock(string Kind, string Text, int Level = 0);

/// <summary>
/// Headings, lists, and paragraphs from a host description. The sheet needs formatted markdown
/// above the ticket list, not the raw source.
/// </summary>
public static class TaskSheetMarkdown
{
    public static IReadOnlyList<TaskSheetMarkdownBlock> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return [];

        var blocks = new List<TaskSheetMarkdownBlock>();
        foreach (var chunk in markdown.Replace("\r\n", "\n", StringComparison.Ordinal)
                     .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var lines = chunk.Split('\n');
            if (lines.All(line => line.TrimStart().StartsWith("- ", StringComparison.Ordinal)))
            {
                blocks.AddRange(lines.Select(line => new TaskSheetMarkdownBlock("list", line.TrimStart()[2..].Trim())));
                continue;
            }

            var first = lines[0];
            var hashes = 0;
            while (hashes < first.Length && first[hashes] == '#')
                hashes++;
            if (hashes is > 0 and <= 3 && hashes < first.Length && first[hashes] == ' ')
            {
                blocks.Add(new("heading", first[(hashes + 1)..].TrimEnd('#', ' '), hashes));
                var rest = string.Join('\n', lines.Skip(1)).Trim();
                if (rest.Length > 0)
                    blocks.Add(new("paragraph", rest));
                continue;
            }

            blocks.Add(new("paragraph", string.Join(' ', lines.Select(line => line.Trim()))));
        }

        return blocks;
    }
}
