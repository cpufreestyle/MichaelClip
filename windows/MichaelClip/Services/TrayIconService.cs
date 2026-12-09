using System.Windows;
using MichaelClip.Sync;

namespace MichaelClip.Services;

// MARK: - Tray icon
// MichaelClip is a background tool: the window is only needed when the user
// wants to look at the clipboard or pair a device. Without a tray icon the
// app can end up running with its window minimised and no visible way back
// in, which reads as "the app will not open".
//
// WinForms' NotifyIcon is used because it is the only supported way to put
// an icon in the notification area without a native dependency. It shares
// the WPF thread's message pump, so no second dispatcher is needed. The
// WinForms namespace is not imported globally (see the csproj) so that
// Application, Padding and Timer stay unambiguous.

public sealed class TrayIconService : IDisposable
{
    private System.Windows.Forms.NotifyIcon? icon;

    /// Set by App so the tray menu can start an update check on demand.
    public Action? OnCheckUpdates { get; set; }

    public void Show()
    {
        if (icon is not null) return;

        var notify = new System.Windows.Forms.NotifyIcon
        {
            Text = "MichaelClip 剪贴板同步",
            Icon = LoadIcon(),
            Visible = true
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add(L10n.ShowMain, null, (_, _) => ShowMainWindow());
        menu.Items.Add(L10n.CheckUpdates, null, (_, _) => OnCheckUpdates?.Invoke());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(L10n.Quit, null, (_, _) => Application.Current.Shutdown());
        notify.ContextMenuStrip = menu;

        // Double-clicking the icon is the familiar way back to a window that
        // was minimised.
        notify.DoubleClick += (_, _) => ShowMainWindow();

        icon = notify;
        Log.Info("tray icon shown");
    }

    private static void ShowMainWindow()
    {
        ShortcutActions.Shared.ShowMain();
    }

    /// Non-modal hint. The app is a background tool, so a dialog box at
    /// startup would be intrusive; a balloon can be ignored safely.
    public void Notify(string title, string text)
    {
        if (icon is null) return;
        try
        {
            icon.ShowBalloonTip(10000, title, text,
                System.Windows.Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Log.Warn($"tray balloon failed: {ex.Message}");
        }
    }

    /// The real app icon, embedded as a WPF resource. Falls back to the
    /// system icon when the resource cannot be read, so a missing icon never
    /// keeps the tray entry from appearing.
    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            using var stream = Application.GetResourceStream(uri)?.Stream;
            if (stream is not null) return new System.Drawing.Icon(stream);
        }
        catch (Exception ex)
        {
            Log.Warn($"tray icon resource failed: {ex.Message}");
        }
        return System.Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        if (icon is null) return;
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
        icon = null;
    }
}
