namespace MichaelClip.Sync;

// MARK: - Keyboard key model, mirrors com.crosspaste.listener.KeyboardKey
// A key is identified by a name, a code, and a raw code. Matching a physical
// key press against a definition is what makes a shortcut configurable without
// hard-coding key codes in the listener.

public sealed record KeyboardKey(string Name, int Code, int RawCode)
{
    public override string ToString() => Name;
}

// MARK: - The key set, mirrors com.crosspaste.listener.WindowsKeyboardKeys
// The codes are JNativeHook virtual-key codes, not Win32 virtual keys. That
// matters: CrossPaste stores its defaults as these codes
// (shortcut_keys/Windows.properties has paste=29+47, show_main=42+3675+51),
// so using the same numbering means a shortcut is interchangeable with
// CrossPaste and a user migrating finds the same bindings already set.
//
// 29 = Ctrl, 42 = Shift, 56 = Alt, 3675 = Meta (the Windows key),
// 1 = Esc, 31 = S, 24 = O, 47 = V.

public static class KeyboardKeys
{
    public static readonly KeyboardKey Enter = new("Enter", 28, 28);
    public static readonly KeyboardKey Esc = new("Esc", 1, 1);
    public static readonly KeyboardKey Delete = new("Delete", 3667, 3667);
    public static readonly KeyboardKey Backspace = new("Backspace", 14, 14);
    public static readonly KeyboardKey Tab = new("Tab", 15, 15);
    public static readonly KeyboardKey Space = new("Space", 57, 57);
    public static readonly KeyboardKey Backtick = new("`", 41, 41);
    public static readonly KeyboardKey Up = new("Up", 57416, 57416);
    public static readonly KeyboardKey Down = new("Down", 57424, 57424);
    public static readonly KeyboardKey Left = new("Left", 57419, 57419);
    public static readonly KeyboardKey Right = new("Right", 57421, 57421);

    public static readonly KeyboardKey Ctrl = new("Ctrl", 29, 29);
    public static readonly KeyboardKey Alt = new("Alt", 56, 56);
    public static readonly KeyboardKey Shift = new("Shift", 42, 42);

    // "Command" is the macOS modifier. On Windows it maps to the Windows key
    // (Meta), which is what a Mac user expects to press for a ⌘ shortcut.
    public static readonly KeyboardKey Command = new("Command", 3675, 3675);

    public static readonly KeyboardKey Comma = new(",", 51, 51);
    public static readonly KeyboardKey Period = new(".", 52, 52);
    public static readonly KeyboardKey Slash = new("/", 53, 53);
    public static readonly KeyboardKey Semicolon = new(";", 39, 39);
    public static readonly KeyboardKey Quote = new("'", 40, 40);
    public static readonly KeyboardKey OpenBracket = new("[", 26, 26);
    public static readonly KeyboardKey CloseBracket = new("]", 27, 27);
    public static readonly KeyboardKey BackSlash = new("\\", 43, 43);

    /// Every key, so the settings UI can offer them when rebinding.
    public static readonly IReadOnlyList<KeyboardKey> All = new[]
    {
        Enter, Esc, Delete, Backspace, Tab, Space, Backtick,
        Up, Down, Left, Right,
        Ctrl, Alt, Shift, Command,
        Comma, Period, Slash, Semicolon, Quote,
        OpenBracket, CloseBracket, BackSlash,
        // Letters and digits, the ones a shortcut is actually bound to.
        new KeyboardKey("A", 30, 30),
        new KeyboardKey("B", 48, 48),
        new KeyboardKey("C", 46, 46),
        new KeyboardKey("D", 32, 32),
        new KeyboardKey("E", 18, 18),
        new KeyboardKey("F", 33, 33),
        new KeyboardKey("G", 34, 34),
        new KeyboardKey("H", 35, 35),
        new KeyboardKey("I", 23, 23),
        new KeyboardKey("J", 36, 36),
        new KeyboardKey("K", 37, 37),
        new KeyboardKey("L", 38, 38),
        new KeyboardKey("M", 50, 50),
        new KeyboardKey("N", 49, 49),
        new KeyboardKey("O", 24, 24),
        new KeyboardKey("P", 25, 25),
        new KeyboardKey("Q", 16, 16),
        new KeyboardKey("R", 19, 19),
        new KeyboardKey("S", 31, 31),
        new KeyboardKey("T", 20, 20),
        new KeyboardKey("U", 22, 22),
        new KeyboardKey("V", 47, 47),
        new KeyboardKey("W", 17, 17),
        new KeyboardKey("X", 45, 45),
        new KeyboardKey("Y", 21, 21),
        new KeyboardKey("Z", 44, 44),
        new KeyboardKey("0", 11, 11),
        new KeyboardKey("1", 2, 2),
        new KeyboardKey("2", 3, 3),
        new KeyboardKey("3", 4, 4),
        new KeyboardKey("4", 5, 5),
        new KeyboardKey("5", 6, 6),
        new KeyboardKey("6", 7, 7),
        new KeyboardKey("7", 8, 8),
        new KeyboardKey("8", 9, 9),
        new KeyboardKey("9", 10, 10),
    };

    private static readonly Dictionary<int, KeyboardKey> ByCode = All.ToDictionary(k => k.Code);

    public static KeyboardKey? FromCode(int code) => ByCode.TryGetValue(code, out var key) ? key : null;


    /// Win32 virtual-key code -> JNativeHook code, for the keys a shortcut can
    /// use. The keyboard hook receives Win32 codes, while the key table above
    /// is numbered in JNativeHook codes so bindings stay interchangeable with
    /// CrossPaste's. Keys absent from this map are ignored rather than guessed
    /// at, so an unmapped key never fires an action by accident.
    private static readonly Dictionary<int, int> Win32ToJnh = new()
    {
        [0x1B] = 1,     // Esc
        [0x0D] = 28,    // Enter
        [0x08] = 14,    // Backspace
        [0x09] = 15,    // Tab
        [0x20] = 57,    // Space
        [0x2E] = 3667,  // Delete
        [0x26] = 57416, // Up
        [0x28] = 57424, // Down
        [0x25] = 57419, // Left
        [0x27] = 57421, // Right
        [0xC0] = 41,    // Backtick
        [0xBA] = 39,    // Semicolon
        [0xDE] = 40,    // Quote
        [0xDB] = 26,    // Open bracket
        [0xDD] = 27,    // Close bracket
        [0xDC] = 43,    // Back slash
        [0xBC] = 51,    // Comma
        [0xBE] = 52,    // Period
        [0xBF] = 53,    // Slash
        [0x10] = 42,    // Shift
        [0x11] = 29,    // Ctrl
        [0x12] = 56,    // Alt
        [0x5B] = 3675,  // Left Windows
        [0x5C] = 3675,  // Right Windows
        // Letters and digits.
        [0x41] = 30, [0x42] = 48, [0x43] = 46, [0x44] = 32, [0x45] = 18,
        [0x46] = 33, [0x47] = 34, [0x48] = 35, [0x49] = 23, [0x4A] = 36,
        [0x4B] = 37, [0x4C] = 38, [0x4D] = 50, [0x4E] = 49, [0x4F] = 24,
        [0x50] = 25, [0x51] = 16, [0x52] = 19, [0x53] = 31, [0x54] = 20,
        [0x55] = 22, [0x56] = 47, [0x57] = 17, [0x58] = 45, [0x59] = 21,
        [0x5A] = 44,
        [0x30] = 11, [0x31] = 2, [0x32] = 3, [0x33] = 4, [0x34] = 5,
        [0x35] = 6, [0x36] = 7, [0x37] = 8, [0x38] = 9, [0x39] = 10,
    };

    /// Translates a Win32 virtual-key code to the JNativeHook code the key
    /// table uses. Returns -1 for keys a shortcut cannot use.
    public static int FromWin32Code(int win32Code) =>
        Win32ToJnh.TryGetValue(win32Code, out var mapped) ? mapped : -1;

    /// The key a Win32 code names, or null when it is not one we track.
    public static KeyboardKey? FromWin32(int win32Code) => FromCode(FromWin32Code(win32Code));

    public static bool IsModifier(KeyboardKey key) =>
        key == Ctrl || key == Alt || key == Shift || key == Command;
}
