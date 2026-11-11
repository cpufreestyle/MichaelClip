using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using MichaelClip.Sync;

namespace MichaelClip.Services;

// MARK: - Global keyboard listener, mirrors com.crosspaste.listener.DesktopShortcutKeysListener
// CrossPaste uses JNativeHook; on Windows the equivalent is a low-level
// keyboard hook (WH_KEYBOARD_LL), which sees every key press before any app
// does. That is what makes a shortcut work while another app is focused.
//
// Two behaviours are copied from CrossPaste because both are user-visible:
//
//  1. Paste suppression. When the app writes to the clipboard it must not then
//     observe its own write as a new clipboard item, or every paste creates a
//     duplicate. A short suppression window after each write prevents that.
//
//  2. Edit mode. While the settings screen is capturing a new binding, key
//     presses are reported to the UI instead of firing actions, so pressing
//     "S" rebinds the shortcut rather than showing the main window.

public sealed class GlobalKeyboardListener : IDisposable
{
    private static readonly Lazy<GlobalKeyboardListener> Lazy = new(() => new GlobalKeyboardListener());
    public static GlobalKeyboardListener Shared => Lazy.Value;

    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;

    private LowLevelKeyboardProc? hook;
    private IntPtr hookId = IntPtr.Zero;

    private readonly Dispatcher dispatcher;
    private readonly object gate = new();

    /// Keys currently held, in press order. A shortcut matches when the held
    /// set equals a binding's key set.
    private readonly List<KeyboardKey> held = new();

    private bool editMode;
    private bool pasteSuppressed;
    private long pasteSuppressUntilTick;

    public event Action<string>? ActionTriggered;
    public event Action<KeyboardKey>? KeyPressed;

    private GlobalKeyboardListener()
    {
        dispatcher = Dispatcher.CurrentDispatcher;
    }

    public bool IsRunning => hookId != IntPtr.Zero;

    /// When true, key presses are reported to the settings UI instead of
    /// firing actions.
    public bool EditMode
    {
        get => editMode;
        set => editMode = value;
    }

    public void Start()
    {
        if (hookId != IntPtr.Zero) return;
        hook = HookCallback;
        hookId = SetWindowsHookEx(WhKeyboardLl, hook, GetModuleHandle(Process.GetCurrentProcess().MainModule!.ModuleName), 0);
        if (hookId == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            Log.Error($"keyboard hook failed with Win32 error {error}");
            throw new Win32Exception(error);
        }
        Log.Info("global keyboard listener started");
    }

    public void Stop()
    {
        if (hookId == IntPtr.Zero) return;
        UnhookWindowsHookEx(hookId);
        hookId = IntPtr.Zero;
        hook = null;
        lock (gate) held.Clear();
        Log.Info("global keyboard listener stopped");
    }

    /// Suppresses the next clipboard observation for a short window. Called
    /// right after the app writes to the clipboard itself.
    public void BeginPasteSuppression()
    {
        lock (gate)
        {
            pasteSuppressed = true;
            pasteSuppressUntilTick = Environment.TickCount64 + 500;
        }
    }

    public bool IsPasteSuppressed
    {
        get
        {
            lock (gate)
            {
                if (!pasteSuppressed) return false;
                if (Environment.TickCount64 > pasteSuppressUntilTick)
                {
                    pasteSuppressed = false;
                    return false;
                }
                return true;
            }
        }
    }


    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = wParam.ToInt32();
            var isDown = message is WmKeyDown or WmSysKeyDown;
            var isUp = message is WmKeyUp or WmSysKeyUp;

            if (isDown || isUp)
            {
                // The hook reports Win32 virtual-key codes, while the key
                // table is numbered in JNativeHook codes so bindings stay
                // interchangeable with CrossPaste's. Translate on the way in.
                var vkCode = Marshal.ReadInt32(lParam);
                var key = KeyboardKeys.FromWin32(vkCode);

                if (key is not null)
                {
                    lock (gate)
                    {
                        if (isDown)
                        {
                            if (!held.Contains(key))
                            {
                                held.Add(key);
                            }
                        }
                        else
                        {
                            held.Remove(key);
                        }
                    }

                    if (isDown)
                    {
                        dispatcher.BeginInvoke(() => OnKeyDown(key));
                    }
                }
            }
        }

        return CallNextHookEx(hookId, nCode, wParam, lParam);
    }

    private void OnKeyDown(KeyboardKey key)
    {
        // Edit mode: report the key so the settings screen can capture a
        // binding, and swallow it so it does not also fire an action.
        if (editMode)
        {
            KeyPressed?.Invoke(key);
            return;
        }

        List<KeyboardKey> snapshot;
        lock (gate)
        {
            snapshot = held.ToList();
        }

        var match = Match(snapshot);
        if (match is null) return;

        Log.Info($"shortcut fired: {match}");
        ActionTriggered?.Invoke(match);
    }

    /// Finds the action whose binding is exactly the held key set. Comparing
    /// sets rather than prefixes means a longer binding wins over a shorter
    /// one that happens to be a subset, so ⌘⇧S does not also trigger ⌘S.
    private static string? Match(List<KeyboardKey> held)
    {
        var bindings = ShortcutKeys.Current;
        string? best = null;
        var bestCount = -1;

        foreach (var (action, keys) in bindings)
        {
            if (keys.Count == 0) continue;
            if (keys.Count != held.Count) continue;
            if (!keys.All(held.Contains)) continue;

            if (keys.Count > bestCount)
            {
                best = action;
                bestCount = keys.Count;
            }
        }

        return best;
    }

    public void Dispose() => Stop();

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
}
