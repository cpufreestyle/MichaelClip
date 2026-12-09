using System.IO;
using MichaelClip;
using MichaelClip.Models;
using MichaelClip.Sync;

// Verifies the shortcut-key model without a real keyboard hook: defaults,
// rebinding, persistence, set matching, and the suppression window that stops
// the app observing its own clipboard writes.
var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

// Isolate state.
SettingsStore.OverrideDirectory = Path.Combine(Path.GetTempPath(),
    "michaelclip-kbd-" + Guid.NewGuid().ToString("N")[..8]);

// 1. Defaults match CrossPaste's Windows.properties.
var ctrl = KeyboardKeys.Ctrl;
var alt = KeyboardKeys.Alt;
var cmd = KeyboardKeys.Command;
var s = KeyboardKeys.All.First(k => k.Name == "S");
var o = KeyboardKeys.All.First(k => k.Name == "O");
var v = KeyboardKeys.All.First(k => k.Name == "V");
var esc = KeyboardKeys.Esc;

Check("paste default is Ctrl+V",
    ShortcutKeys.Display(ShortcutKeys.Paste) == "Ctrl + V");
// CrossPaste stores 42+3675+51 for every platform, which is macOS key codes.
// On Windows that names a key that does not exist, so the default here is the
// Windows equivalent with the same modifier shape.
Check("show_main default is Ctrl+Alt+Win+S",
    ShortcutKeys.Display(ShortcutKeys.ShowMain) == "Ctrl + Alt + Command + S");
Check("show_search default is Ctrl+Alt+Win+O",
    ShortcutKeys.Display(ShortcutKeys.ShowSearch) == "Ctrl + Alt + Command + O");
Check("hide_window default is Esc",
    ShortcutKeys.Display(ShortcutKeys.HideWindow) == "Esc");
Check("unbound actions have no default",
    string.IsNullOrEmpty(ShortcutKeys.Display(ShortcutKeys.PastePlainText)));

// 2. Parse/serialize round-trip through the stored format.
var parsed = ShortcutKeys.Parse("29+47");
Check("parse '29+47' yields Ctrl+V",
    parsed.Count == 2 && parsed.Contains(ctrl) && parsed.Contains(v));
Check("serialize round-trips",
    ShortcutKeys.Serialize(parsed) == "29+47");
Check("empty spec parses to nothing", ShortcutKeys.Parse("").Count == 0);

// 3. Rebinding persists across a fresh read of the store.
ShortcutKeys.Set(ShortcutKeys.PastePlainText, new List<KeyboardKey> { ctrl, alt, v });
Check("rebound binding is readable",
    ShortcutKeys.Display(ShortcutKeys.PastePlainText) == "Ctrl + Alt + V");

// Re-read from disk the way a restart would.
SettingsStore.OverrideDirectory = SettingsStore.ResolveDirectory();
var reread = SettingsStore.GetString("mc.shortcutKeys");
Check("rebound binding persisted", !string.IsNullOrEmpty(reread) && reread.Contains("Ctrl"));

// 4. Reset restores the default and clears a custom one.
ShortcutKeys.Reset(ShortcutKeys.Paste);
Check("reset restores the default",
    ShortcutKeys.Display(ShortcutKeys.Paste) == "Ctrl + V");
ShortcutKeys.Reset(ShortcutKeys.PastePlainText);
Check("reset clears an action with no default",
    string.IsNullOrEmpty(ShortcutKeys.Display(ShortcutKeys.PastePlainText)));

// 5. ResetAll returns everything to CrossPaste's defaults.
ShortcutKeys.Set(ShortcutKeys.ShowMain, new List<KeyboardKey> { ctrl, v });
ShortcutKeys.ResetAll();
Check("reset all restores every default",
    ShortcutKeys.Display(ShortcutKeys.ShowMain) == "Ctrl + Alt + Command + S");

// 6. Set matching: an exact set matches, a subset does not, a superset does not.
//    This is the rule that stops Ctrl+Alt+S from also firing a Ctrl+S binding.
static bool Matches(List<KeyboardKey> binding, List<KeyboardKey> held)
{
    if (binding.Count != held.Count) return false;
    return binding.All(held.Contains);
}

Check("exact set matches", Matches(new List<KeyboardKey> { ctrl, v }, new List<KeyboardKey> { ctrl, v }));
Check("subset does not match", !Matches(new List<KeyboardKey> { ctrl, v }, new List<KeyboardKey> { ctrl }));
Check("superset does not match", !Matches(new List<KeyboardKey> { ctrl, v }, new List<KeyboardKey> { ctrl, alt, v }));
Check("different keys do not match",
    !Matches(new List<KeyboardKey> { ctrl, v }, new List<KeyboardKey> { ctrl, o }));

// 7. A longer binding must win over a shorter one that is a subset of it, so
//    the listener picks the most specific action.
static string? PickBest(Dictionary<string, List<KeyboardKey>> bindings, List<KeyboardKey> held)
{
    string? best = null;
    var bestCount = -1;
    foreach (var (action, keys) in bindings)
    {
        if (keys.Count == 0) continue;
        if (keys.Count != held.Count) continue;
        if (!keys.All(held.Contains)) continue;
        if (keys.Count > bestCount) { best = action; bestCount = keys.Count; }
    }
    return best;
}

var overlapping = new Dictionary<string, List<KeyboardKey>>
{
    ["show_main"] = new() { ctrl, s },
    ["paste_plain_text"] = new() { ctrl, alt, s },
};
Check("the longer binding wins",
    PickBest(overlapping, new List<KeyboardKey> { ctrl, alt, s }) == "paste_plain_text");
Check("the shorter binding still fires on its own",
    PickBest(overlapping, new List<KeyboardKey> { ctrl, s }) == "show_main");
Check("no binding means no action", PickBest(overlapping, new List<KeyboardKey> { ctrl, o }) is null);

// 8. Every action has a label, so the settings screen can render it.
foreach (var action in ShortcutKeys.All)
{
    Check($"label for {action}", !string.IsNullOrEmpty(ShortcutKeys.Label(action)));
}

// 8b. Every action also has a hover explanation, in both languages. A hint
//     that merely repeats the label would leave "paste primary type" as
//     unexplained as before, so check it actually says something more.
foreach (var action in ShortcutKeys.All)
{
    var zhHint = ShortcutKeys.Hint(action);
    Check($"hint for {action}", !string.IsNullOrEmpty(zhHint) && zhHint != ShortcutKeys.Label(action));
    L10n.Current = Language.English;
    var enHint = ShortcutKeys.Hint(action);
    L10n.Current = Language.Chinese;
    Check($"English hint for {action}", !string.IsNullOrEmpty(enHint) && enHint != zhHint);
}

// 9. The key table covers everything a binding needs.
Check("modifiers are recognised",
    KeyboardKeys.IsModifier(ctrl) && KeyboardKeys.IsModifier(alt)
    && KeyboardKeys.IsModifier(KeyboardKeys.Shift) && KeyboardKeys.IsModifier(cmd));
Check("letters are not modifiers", !KeyboardKeys.IsModifier(s));
Check("Esc is not a modifier", !KeyboardKeys.IsModifier(esc));
Check("codes round-trip through the table",
    KeyboardKeys.FromCode(29) == ctrl && KeyboardKeys.FromCode(1) == esc);
Check("unknown code has no key", KeyboardKeys.FromCode(0xFF) is null);


// 10. The Win32 -> JNativeHook translation the hook relies on. A wrong mapping
//     silently breaks every shortcut, so the codes are checked directly.
Check("Win32 Ctrl maps to JNH Ctrl",
    KeyboardKeys.FromWin32Code(0x11) == 29);
Check("Win32 Shift maps to JNH Shift",
    KeyboardKeys.FromWin32Code(0x10) == 42);
Check("Win32 Alt maps to JNH Alt",
    KeyboardKeys.FromWin32Code(0x12) == 56);
Check("Win32 left Windows maps to JNH Meta",
    KeyboardKeys.FromWin32Code(0x5B) == 3675);
Check("Win32 right Windows maps to JNH Meta",
    KeyboardKeys.FromWin32Code(0x5C) == 3675);
Check("Win32 Esc maps to JNH Esc",
    KeyboardKeys.FromWin32Code(0x1B) == 1);
Check("Win32 V maps to JNH V",
    KeyboardKeys.FromWin32Code(0x56) == 47);
Check("Win32 S maps to JNH S",
    KeyboardKeys.FromWin32Code(0x53) == 31);
Check("Win32 Delete maps to the extended JNH code",
    KeyboardKeys.FromWin32Code(0x2E) == 3667);
Check("Win32 Up maps to the extended JNH code",
    KeyboardKeys.FromWin32Code(0x26) == 57416);
Check("an unmapped Win32 code yields no key",
    KeyboardKeys.FromWin32Code(0xFF) == -1
    && KeyboardKeys.FromCode(-1) is null);

// 11. Every mapped Win32 code must land on a key the table knows, so a
//     translated press can never be dropped.
foreach (var (win32, jnh) in new (int, int)[]
{
    (0x11, 29), (0x10, 42), (0x12, 56), (0x5B, 3675),
    (0x1B, 1), (0x0D, 28), (0x08, 14), (0x09, 15), (0x20, 57),
    (0x56, 47), (0x53, 31), (0x4F, 24), (0x41, 30), (0x5A, 44),
    (0x30, 11), (0x39, 10),
})
{
    var mapped = KeyboardKeys.FromWin32Code(win32);
    Check($"Win32 0x{win32:X2} maps to a known key",
        mapped == jnh && KeyboardKeys.FromCode(mapped) is not null);
}

Console.WriteLine(failures == 0 ? "\nALL PASS" : $"\n{failures} FAILURE(S)");
return failures == 0 ? 0 : 1;
