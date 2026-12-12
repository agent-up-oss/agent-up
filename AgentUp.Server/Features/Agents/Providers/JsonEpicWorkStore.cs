using System.Text.Json;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Features.Agents.Providers;

/// <summary>Epic assessments on disk, outside the working tree, the same way the task queue is stored.</summary>
public sealed class JsonEpicWorkStore : IEpicWorkStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly object _gate = new();

    public JsonEpicWorkStore(string dataDirectory) => _path = Path.Join(dataDirectory, "epic-work.json");

    public IReadOnlyList<EpicWorkItem> List()
    {
        lock (_gate)
            return Read().Items;
    }

    public void Save(IReadOnlyList<EpicWorkItem> items)
    {
        lock (_gate)
        {
            var state = Read();
            Write(state with { Items = [.. items] });
        }
    }

    public IReadOnlyList<EpicAssessmentReceipt> Receipts()
    {
        lock (_gate)
            return Read().Receipts;
    }

    public void AddReceipt(EpicAssessmentReceipt receipt)
    {
        lock (_gate)
        {
            var state = Read();
            var receipts = state.Receipts
                .Where(item => !(item.Owner == receipt.Owner
                    && item.Repository == receipt.Repository
                    && item.EpicNumber == receipt.EpicNumber
                    && item.MergedPullNumber == receipt.MergedPullNumber
                    && item.Outcome == receipt.Outcome
                    && item.ModuleId == receipt.ModuleId && item.SourceOrigin == receipt.SourceOrigin))
                .ToList();
            receipts.Add(receipt);
            Write(state with { Receipts = receipts });
        }
    }

    private EpicWorkState Read()
    {
        if (!File.Exists(_path))
            return new([], []);
        try
        {
            return JsonSerializer.Deserialize<EpicWorkState>(File.ReadAllText(_path), Options) ?? new([], []);
        }
        catch (JsonException)
        {
            return new([], []);
        }
    }

    private void Write(EpicWorkState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, Options));
        File.Move(temporary, _path, true);
    }
}
