using System.Text.Json;
using System.Text.Json.Serialization;

namespace MichaelClip.Sync;

// MARK: - Shortcut keys, mirrors com.crosspaste.listener.DesktopShortcutKeys
// Nine actions, each bound to a list of keys that must be held together. The
// defaults come from CrossPaste's shortcut_keys/Windows.properties, so a user
// moving from CrossPaste finds the same keys already set. Every binding is
// editable and persisted, which is what the settings screen shows.

public static class ShortcutKeys
{
    // The action identifiers, matching CrossPaste's constant names.
    public const string Paste = "paste";
    public const string PastePlainText = "paste_plain_text";
    public const string PastePrimaryType = "paste_primary_type";
    public const string PasteLocalLast = "paste_local_last";
    public const string PasteRemoteLast = "paste_remote_last";
    public const string ShowMain = "show_main";
    public const string ShowSearch = "show_search";
    public const string HideWindow = "hide_window";
    public const string TogglePasteboardMonitoring = "toggle_pasteboard_monitoring";
    public const string ToggleEncrypt = "toggle_encrypt";

    public static readonly string[] All =
    {
        Paste, PastePlainText, PastePrimaryType, PasteLocalLast, PasteRemoteLast,
        ShowMain, ShowSearch, HideWindow, TogglePasteboardMonitoring, ToggleEncrypt
    };

    /// Default bindings, as "<code>+<code>" strings in JNativeHook codes.
    ///
    /// `paste` is CrossPaste's own Windows default (29+47 = Ctrl+V), so a user
    /// moving from CrossPaste finds it already set.
    ///
    /// The window shortcuts deliberately differ from CrossPaste's files. Those
    /// files store `42+3675+51` for every platform, which is macOS key codes
    /// (42=Shift, 3675=Cmd, 51=S); reused verbatim on Windows it names a key
    /// that does not exist there. These are the Windows equivalents:
    /// Ctrl+Alt+Win+S / Ctrl+Alt+Win+O, which keep the same modifier shape.
    private static readonly Dictionary<string, string> Defaults = new()
    {
        [Paste] = "29+47",
        [PastePlainText] = "",
        [PastePrimaryType] = "",
        [PasteLocalLast] = "",
        [PasteRemoteLast] = "",
        [ShowMain] = "29+56+3675+31",
        [ShowSearch] = "29+56+3675+24",
        [HideWindow] = "1",
        [TogglePasteboardMonitoring] = "",
        [ToggleEncrypt] = ""
    };

    private const string Key = "mc.shortcutKeys";

    private static Dictionary<string, List<KeyboardKey>>? cache;

    /// Current bindings, action name -> the keys that trigger it.
    public static Dictionary<string, List<KeyboardKey>> Current
    {
        get
        {
            if (cache is not null) return cache;

            var raw = SettingsStore.GetString(Key);
            var map = new Dictionary<string, List<KeyboardKey>>();

            if (!string.IsNullOrEmpty(raw))
            {
                try
                {
                    var decoded = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(raw);
                    if (decoded is not null)
                    {
                        foreach (var (action, names) in decoded)
                        {
                            var keys = names
                                .Select(keyName => KeyboardKeys.All.FirstOrDefault(k => k.Name == keyName))
                                .Where(k => k is not null)
                                .Select(k => k!)
                                .ToList();
                            map[action] = keys;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn($"shortcut keys decode failed: {ex.Message}");
                }
            }

            // Fill in anything missing from the defaults, so an action added
            // later still has a binding.
            foreach (var (action, spec) in Defaults)
            {
                if (!map.ContainsKey(action))
                {
                    map[action] = Parse(spec);
                }
            }

            cache = map;
            return map;
        }
    }

    /// Parses "42+3675+51" into the keys it names.
    public static List<KeyboardKey> Parse(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return new List<KeyboardKey>();
        return spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(codeText => int.TryParse(codeText, out var code) ? KeyboardKeys.FromCode(code) : null)
            .Where(k => k is not null)
            .Select(k => k!)
            .ToList();
    }

    public static string Serialize(List<KeyboardKey> keys) =>
        string.Join('+', keys.Select(k => k.Code.ToString()));

    /// Human-readable form, e.g. "Ctrl + Alt + S". Matches how the settings
    /// screen renders a binding.
    public static string Display(List<KeyboardKey> keys) =>
        keys.Count == 0 ? "" : string.Join(" + ", keys.Select(k => k.Name));

    public static string Display(string action) =>
        Display(Current.TryGetValue(action, out var keys) ? keys : new List<KeyboardKey>());

    /// Replaces one action's binding and persists the whole map.
    public static void Set(string action, List<KeyboardKey> keys)
    {
        var map = Current;
        map[action] = keys;
        Persist(map);
    }

    public static void Reset(string action)
    {
        var map = Current;
        map[action] = Parse(Defaults.TryGetValue(action, out var d) ? d : "");
        Persist(map);
    }

    public static void ResetAll()
    {
        var map = new Dictionary<string, List<KeyboardKey>>();
        foreach (var (action, spec) in Defaults)
        {
            map[action] = Parse(spec);
        }
        Persist(map);
    }

    private static void Persist(Dictionary<string, List<KeyboardKey>> map)
    {
        var encoded = map.ToDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.Select(k => k.Name).ToList());
        SettingsStore.Set(Key, JsonSerializer.Serialize(encoded));
        cache = map;
        Log.Info($"shortcut keys updated ({map.Count(kvp => kvp.Value.Count > 0)} bound)");
    }

    /// Localized label for an action, shown in the settings list.
    public static string Label(string action) => action switch
    {
        Paste => L10n.ActionPaste,
        PastePlainText => L10n.ActionPastePlainText,
        PastePrimaryType => L10n.ActionPastePrimaryType,
        PasteLocalLast => L10n.ActionPasteLocalLast,
        PasteRemoteLast => L10n.ActionPasteRemoteLast,
        ShowMain => L10n.ShowMain,
        ShowSearch => L10n.ShowSearch,
        HideWindow => L10n.ActionHideWindow,
        TogglePasteboardMonitoring => L10n.ActionToggleMonitoring,
        ToggleEncrypt => L10n.ActionToggleEncrypt,
        _ => action
    };

    /// Hover explanation in the settings list. Shortcut names like "paste
    /// primary type" are CrossPaste jargon, so the list explains what each
    /// one actually does instead of making the user guess.
    public static string Hint(string action) => action switch
    {
        Paste => L10n.TipActionPaste,
        PastePlainText => L10n.TipActionPastePlainText,
        PastePrimaryType => L10n.TipActionPastePrimaryType,
        PasteLocalLast => L10n.TipActionPasteLocalLast,
        PasteRemoteLast => L10n.TipActionPasteRemoteLast,
        ShowMain => L10n.ShowMainHint,
        ShowSearch => L10n.ShowSearchHint,
        HideWindow => L10n.TipActionHideWindow,
        TogglePasteboardMonitoring => L10n.TipActionToggleMonitoring,
        ToggleEncrypt => L10n.TipActionToggleEncrypt,
        _ => Label(action)
    };
}
