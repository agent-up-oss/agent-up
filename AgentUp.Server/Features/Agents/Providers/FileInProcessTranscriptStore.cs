using System.Text.Json;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Providers;

/// <summary>
/// Transcripts on disk under the Server data directory, one file per in-process session, so an
/// epic manager that stops and later wakes still has the conversation it already had.
/// </summary>
public sealed class FileInProcessTranscriptStore : IInProcessTranscriptStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private readonly string _root;
    private readonly object _gate = new();

    public FileInProcessTranscriptStore(string dataDirectory) =>
        _root = Path.Join(dataDirectory, "in-process-sessions");

    public IReadOnlyList<InProcessChatMessage>? Load(string workspaceId, string sessionId)
    {
        var path = PathFor(workspaceId, sessionId);
        lock (_gate)
        {
            if (!File.Exists(path))
                return null;
            try
            {
                return JsonSerializer.Deserialize<List<InProcessChatMessage>>(File.ReadAllText(path), Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public void Save(string workspaceId, string sessionId, IReadOnlyList<InProcessChatMessage> history)
    {
        var path = PathFor(workspaceId, sessionId);
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(history, Options));
            File.Move(temporary, path, true);
        }
    }

    private string PathFor(string workspaceId, string sessionId)
    {
        var workspace = Uri.EscapeDataString(workspaceId);
        var session = Uri.EscapeDataString(sessionId);
        var path = Path.GetFullPath(Path.Join(_root, workspace, session + ".json"));
        var root = Path.GetFullPath(_root) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.Ordinal))
            throw new InvalidOperationException("The in-process transcript path left its store.");
        return path;
    }
}
