using System.IO;
using System.Text.Json;

namespace MichaelClip.Sync;

// MARK: - Settings persistence
// Values are stored as JSON under %APPDATA%\MichaelClip so they survive an
// app update, matching the macOS UserDefaults behaviour closely enough for
// the fields the sync protocol depends on.

public static class SettingsStore
{
    private static readonly Lazy<Dictionary<string, JsonElement>> Cache = new(Load);
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MichaelClip", "settings.json");

    /// Redirects the settings folder. Tests set this so each run gets its own
    /// state instead of sharing the installed app's.
    public static string? OverrideDirectory { get; set; }

    private static string ResolvePath() => Path.Combine(ResolveDirectory(), "settings.json");

    /// The folder holding settings, so other files share the same location.
    public static string ResolveDirectory() => OverrideDirectory
        ?? Path.GetDirectoryName(FilePath)!;

    private static Dictionary<string, JsonElement> Load()
    {
        try
        {
            var path = ResolvePath();
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)
                       ?? new Dictionary<string, JsonElement>();
            }
        }
        catch
        {
            // A corrupt settings file must not stop the app from starting;
            // fall through and let the defaults regenerate it.
        }
        return new Dictionary<string, JsonElement>();
    }

    public static string GetOrCreate(string key, Func<string> create)
    {
        lock (Cache)
        {
            if (Cache.Value.TryGetValue(key, out var existing)
                && existing.ValueKind == JsonValueKind.String)
            {
                var text = existing.GetString();
                if (!string.IsNullOrEmpty(text)) return text;
            }

            var value = create();
            Set(key, value);
            return value;
        }
    }

    public static string? GetString(string key)
    {
        lock (Cache)
        {
            return Cache.Value.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        }
    }

    public static void Set(string key, string value)
    {
        lock (Cache)
        {
            Cache.Value[key] = JsonSerializer.SerializeToElement(value);
            Flush();
        }
    }

    public static void Set(string key, bool value)
    {
        lock (Cache)
        {
            Cache.Value[key] = JsonSerializer.SerializeToElement(value);
            Flush();
        }
    }

    public static bool GetBool(string key, bool fallback = false)
    {
        lock (Cache)
        {
            return Cache.Value.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.True
                ? true
                : Cache.Value.TryGetValue(key, out v) && v.ValueKind == JsonValueKind.False
                    ? false
                    : fallback;
        }
    }

    public static int GetInt(string key, int fallback)
    {
        lock (Cache)
        {
            return Cache.Value.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetInt32()
                : fallback;
        }
    }

    public static void Set(string key, int value)
    {
        lock (Cache)
        {
            Cache.Value[key] = JsonSerializer.SerializeToElement(value);
            Flush();
        }
    }

    private static void Flush()
    {
        try
        {
            var path = ResolvePath();
            var dir = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(Cache.Value));
        }
        catch
        {
            // Settings are best-effort: a read-only profile must not crash sync.
        }
    }
}
