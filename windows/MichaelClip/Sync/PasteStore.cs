using System.IO;
using System.Text.Json;
using MichaelClip.Models;

namespace MichaelClip.Sync;

// MARK: - Shared paste store, mirrors com.crosspaste.paste.PasteDao
// Holds the same PasteData rows the other platforms write, newest first,
// capped so the file stays small.

public sealed class PasteStore
{
    private static readonly Lazy<PasteStore> Lazy = new(() => new PasteStore());
    public static PasteStore Shared => Lazy.Value;

    private readonly object gate = new();
    private readonly List<PasteData> items = new();
    private const int MaxItems = 500;

    private static string StoreFile => Path.Combine(SettingsStore.ResolveDirectory(), "pastes.json");

    /// Bound by the UI. A plain list plus a change event keeps the sync layer
    /// free of any Windows Desktop dependency, so it can be tested anywhere.
    public List<PasteData> Items { get; } = new();

    public event Action? Changed;

    private PasteStore()
    {
        Load();
    }

    public void Add(PasteData data)
    {
        lock (gate)
        {
            // A capture and a received push can describe the same content
            // within a second of each other. Without this the list fills with
            // duplicates when the relay echoes a paste back.
            if (items.Count > 0)
            {
                var first = items[0];
                if (first.Hash == data.Hash && Math.Abs(first.CreateTime - data.CreateTime) < 2000)
                {
                    return;
                }
            }

            items.Insert(0, data);
            while (items.Count > MaxItems)
            {
                items.RemoveAt(items.Count - 1);
            }
            EnforceStorageLimitLocked();
            Items.Clear();
            Items.AddRange(items);
            Save();
        }

        Changed?.Invoke();
    }

    public List<PasteData> All()
    {
        lock (gate) return items.ToList();
    }

    /// Drops the oldest rows until the store fits maxStorageMB. Mirrors the
    /// macOS storage settings: once the cap is exceeded, trim down to
    /// (cap × cleanupPercent/100) so the file does not churn on every paste.
    private void EnforceStorageLimitLocked()
    {
        var maxMb = SettingsStore.GetInt("maxStorageMB", 2000);
        if (maxMb <= 0) return;

        var cap = (long)maxMb * 1024 * 1024;
        var total = items.Sum(p => p.Size);
        if (total <= cap) return;

        var percent = SettingsStore.GetInt("cleanupPercent", 30);
        if (percent is < 10 or > 90) percent = 30;
        var target = cap * percent / 100;

        while (items.Count > 0 && total > target)
        {
            total -= items[^1].Size;
            items.RemoveAt(items.Count - 1);
        }
    }

    public void Remove(long id)
    {
        lock (gate)
        {
            var idx = items.FindIndex(p => p.Id == id);
            if (idx < 0) return;
            items.RemoveAt(idx);
            Items.Clear();
            Items.AddRange(items);
            Save();
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (gate)
        {
            items.Clear();
            Items.Clear();
            try
            {
                if (File.Exists(StoreFile)) File.Delete(StoreFile);
            }
            catch { /* best effort */ }
            Changed?.Invoke();
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(StoreFile)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(StoreFile, JsonSerializer.Serialize(items));
        }
        catch (Exception ex)
        {
            Log.Warn($"paste save failed: {ex.Message}");
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(StoreFile)) return;
            var loaded = JsonSerializer.Deserialize<List<PasteData>>(File.ReadAllText(StoreFile));
            if (loaded is null) return;
            items.AddRange(loaded);
            Items.Clear();
            Items.AddRange(loaded);
        }
        catch (Exception ex)
        {
            Log.Warn($"paste load failed: {ex.Message}");
        }
    }
}
