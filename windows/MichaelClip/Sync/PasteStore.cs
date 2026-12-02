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
            // Same content, any age: Windows' own clipboard history treats a
            // repeat copy as "bring the existing row back to the top" rather
            // than a new entry. Before this, copying the same line twice a
            // minute apart produced two identical cards (the log showed
            // triplicate rows), and a peer echo produced two.
            var existingIndex = items.FindIndex(p => p.Hash == data.Hash && p.Hash.Length > 0);
            if (existingIndex == 0)
            {
                items[0].CreateTime = data.CreateTime;
                Items[0].CreateTime = data.CreateTime;
            }
            else if (existingIndex > 0)
            {
                var existing = items[existingIndex];
                existing.CreateTime = data.CreateTime;
                items.RemoveAt(existingIndex);
                Items.RemoveAt(existingIndex);
                items.Insert(0, existing);
                Items.Insert(0, existing);
            }
            else
            {
                // Both lists stay in lockstep, so the mirror is updated in
                // place instead of Clear + AddRange. Copying 500 rows on every
                // copy was pure allocation and made the bound list look reset.
                items.Insert(0, data);
                Items.Insert(0, data);
                TrimLocked();
            }
        }

        ScheduleSave();
        Changed?.Invoke();
    }

    public List<PasteData> All()
    {
        lock (gate) return items.ToList();
    }

    /// The newest row, without allocating a 500-element copy just to take
    /// the first item. Used by the "send clipboard" action.
    public PasteData? Latest()
    {
        lock (gate) return items.Count == 0 ? null : items[0];
    }

    /// Drops the oldest rows until the store fits maxStorageMB. Mirrors the
    /// macOS storage settings: once the cap is exceeded, trim down to
    /// (cap × cleanupPercent/100) so the file does not churn on every paste.
    /// Trims both lists in lockstep: item count first, then the storage cap.
    private void TrimLocked()
    {
        while (items.Count > MaxItems)
        {
            items.RemoveAt(items.Count - 1);
            Items.RemoveAt(Items.Count - 1);
        }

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
            Items.RemoveAt(Items.Count - 1);
        }
    }

    public void Remove(long id)
    {
        bool removed;
        lock (gate)
        {
            var idx = items.FindIndex(p => p.Id == id);
            removed = idx >= 0;
            if (removed)
            {
                items.RemoveAt(idx);
                if (idx < Items.Count && Items[idx].Id == id)
                {
                    Items.RemoveAt(idx);
                }
                else
                {
                    var mirror = Items.FirstOrDefault(p => p.Id == id);
                    if (mirror != null) Items.Remove(mirror);
                }
            }
        }
        if (!removed) return;
        ScheduleSave();
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (gate)
        {
            items.Clear();
            Items.Clear();
            saveTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            try
            {
                if (File.Exists(StoreFile)) File.Delete(StoreFile);
            }
            catch { /* best effort */ }
        }
        Changed?.Invoke();
    }

    // Writing the whole history is O(history). Doing it inline on every copy
    // froze the UI for a few dozen milliseconds and threw away a large string
    // each time, so the write is coalesced: one save per burst of changes,
    // off the UI thread, into a temp file that is then swapped in.
    private Timer? saveTimer;

    private void ScheduleSave()
    {
        var timer = saveTimer;
        if (timer == null)
        {
            lock (gate)
            {
                saveTimer ??= new Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
                timer = saveTimer;
            }
        }
        try
        {
            timer.Change(700, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Shutting down.
        }
    }

    /// Forces a pending write. Called on exit so a copy made a moment before
    /// quitting is not lost to the debounce window.
    public void Flush()
    {
        try
        {
            saveTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        Save();
    }

    private void Save()
    {
        string json;
        lock (gate)
        {
            json = JsonSerializer.Serialize(items);
        }
        try
        {
            var dir = Path.GetDirectoryName(StoreFile)!;
            Directory.CreateDirectory(dir);
            var temp = StoreFile + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, StoreFile, overwrite: true);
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
