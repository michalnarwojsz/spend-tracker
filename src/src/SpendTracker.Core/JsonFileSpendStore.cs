using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpendTracker.Core;

/// <summary>
/// Keeps the pending spends in one JSON file. Each change rewrites the file through a temporary file, so a
/// stop in the middle leaves the old file or the new one, never half of one. One instance per file and process.
/// </summary>
public sealed class JsonFileSpendStore(string path) : IPendingSpendStore
{
    private readonly Lock _lock = new();

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<PendingSpend> All()
    {
        lock (_lock)
        {
            return Load();
        }
    }

    public void Add(PendingSpend entry) => Add([entry]);

    public void Add(IReadOnlyList<PendingSpend> entries)
    {
        lock (_lock)
        {
            var all = Load();
            all.AddRange(entries);
            Save(all);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public PendingSpend? Update(Guid id, Func<PendingSpend, PendingSpend?> change)
    {
        PendingSpend? after;
        bool changed;
        lock (_lock)
        {
            var entries = Load().ToList();
            var index = entries.FindIndex(entry => entry.Id == id);
            if (index < 0)
            {
                return null;
            }

            var before = entries[index];
            after = change(before);
            changed = after != before;
            if (!changed)
            {
                return after;
            }

            if (after is null)
            {
                entries.RemoveAt(index);
            }
            else
            {
                entries[index] = after with { Id = id };
            }

            Save(entries);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return after;
    }

    private List<PendingSpend> Load()
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(path);
            var file = JsonSerializer.Deserialize(stream, PendingSpendJson.Default.PendingSpendFile);
            return (file?.Entries ?? []).OrderBy(entry => entry.CreatedAt).ToList();
        }
        catch (JsonException)
        {
            // Never lose the entries for good: the unreadable file is kept next to the new one.
            File.Move(path, $"{path}.broken-{DateTime.UtcNow:yyyyMMddHHmmss}", overwrite: true);
            return [];
        }
    }

    private void Save(List<PendingSpend> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        using (var stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, new PendingSpendFile(entries), PendingSpendJson.Default.PendingSpendFile);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}

/// <summary>The content of the file.</summary>
internal sealed record PendingSpendFile(List<PendingSpend> Entries);

// Written out at build time, so no reflection is needed, which the trimmed Android build may lack.
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PendingSpendFile))]
internal sealed partial class PendingSpendJson : JsonSerializerContext;
