using Microsoft.Win32;
using System.IO;

namespace MichaelClip.Services;

// MARK: - Launch-at-startup
// Controls whether MichaelClip starts when the user signs in, via the
// per-user Run key (HKCU\...\CurrentVersion\Run). The Run key is the
// standard, clean way for an app to expose a startup toggle: no admin
// rights, survives reboots, and unchecking simply deletes the value.
//
// We deliberately do NOT also keep a Startup-folder shortcut. Two
// mechanisms would launch two processes fighting over port 13129. The
// registry value is the single source of truth and the Settings toggle
// is the only thing that writes it.

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MichaelClip";

    /// Whether the Run-key entry currently exists and points at this exe.
    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            // Treat an entry pointing at a stale path as disabled: the user
            // moved the app, so the old value would only fail to launch.
            return !string.IsNullOrWhiteSpace(value)
                && File.Exists(value.Trim('"'));
        }
        catch
        {
            // A locked or unreadable registry is not worth crashing over; the
            // toggle just reflects "off" and the next toggle retries.
            return false;
        }
    }

    /// Adds the Run-key entry pointing at the running executable.
    public static void Enable()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

        // Quote the path: "Program Files" and the like contain spaces that an
        // unquoted Run value would mis-split into program + argument.
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key?.SetValue(ValueName, $"\"{exe}\"");
    }

    /// Removes the Run-key entry, leaving the shortcut-based startup alone.
    public static void Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // Missing value or a read-only key: nothing to clean up.
        }
    }

    /// Applies the wanted state idempotently, so the toggle can just call this.
    public static void SetEnabled(bool enabled)
    {
        if (enabled) Enable();
        else Disable();
    }
}
