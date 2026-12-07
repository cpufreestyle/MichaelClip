using System.Windows;
using MichaelClip.Models;
using MichaelClip.Sync;
using MichaelClip.Views;

namespace MichaelClip.Services;

// MARK: - Shortcut actions, mirrors com.crosspaste.listener.ShortcutKeysAction
// One handler per action. The listener only decides which action fired; what
// it does lives here, so the same binding can be rebound without touching
// the keyboard code.

public sealed class ShortcutActions
{
    public static ShortcutActions Shared { get; } = new();

    private ShortcutActions() { }

    /// The window the window-related actions operate on. Set when the main
    /// window is created so the actions can show, hide and focus it.
    public Window? MainWindow { get; set; }

    /// The global search window, created lazily.
    private SearchWindow? searchWindow;
    public SearchWindow SearchWindow =>
        searchWindow ??= new SearchWindow();

    public void Run(string action)
    {
        switch (action)
        {
            case ShortcutKeys.ShowMain:
                ShowMain();
                break;

            case ShortcutKeys.ShowSearch:
                ShowSearch();
                break;

            case ShortcutKeys.HideWindow:
                HideWindow();
                break;

            case ShortcutKeys.Paste:
                PasteSelected();
                break;

            case ShortcutKeys.PastePlainText:
                PasteSelected(plainText: true);
                break;

            case ShortcutKeys.PastePrimaryType:
                PasteSelected(primaryType: true);
                break;

            case ShortcutKeys.PasteLocalLast:
                PasteLatest(local: true);
                break;

            case ShortcutKeys.PasteRemoteLast:
                PasteLatest(local: false);
                break;

            case ShortcutKeys.TogglePasteboardMonitoring:
                ClipboardService.Shared.IsEnabled = !ClipboardService.Shared.IsEnabled;
                Log.Info($"clipboard monitoring {(ClipboardService.Shared.IsEnabled ? "on" : "off")}");
                break;

            case ShortcutKeys.ToggleEncrypt:
                var encrypt = !SettingsStore.GetBool("mc.enableEncryptSync");
                SettingsStore.Set("mc.enableEncryptSync", encrypt);
                Log.Info($"encrypt sync {(encrypt ? "on" : "off")}");
                break;

            default:
                Log.Warn($"unknown shortcut action {action}");
                break;
        }
    }

    /// Brings the main window back on screen: restores it from the taskbar,
    /// shows it when it was hidden, and gives it the foreground. Also used
    /// by the second-instance hand-off, so a second launch brings the
    /// running copy forward instead of exiting silently.
    public void ShowMain()
    {
        var window = MainWindow;
        if (window is null) return;
        window.Dispatcher.Invoke(() =>
        {
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }
            window.Show();
            window.Activate();
            window.Topmost = true;
            window.Topmost = false;
            window.Focus();
        });
    }

    /// Opens the global search window, mirroring macOS SearchWindowView.
    private void ShowSearch()
    {
        var sw = SearchWindow;
        if (!sw.IsVisible)
        {
            sw.ShowSearch();
        }
        else
        {
            sw.HideSearch();
        }
    }

    private void HideWindow()
    {
        var window = MainWindow;
        window?.Dispatcher.Invoke(() => window.WindowState = WindowState.Minimized);
    }

    /// Writes an item to the clipboard. `plainText` strips formatting and
    /// `primaryType` writes only the item's dominant type, matching the two
    /// CrossPaste variants.
    private void PasteSelected(bool plainText = false, bool primaryType = false)
    {
        var window = MainWindow as Views.MainWindow;
        var item = window?.SelectedItem ?? PasteStore.Shared.Items.FirstOrDefault();
        if (item is null)
        {
            Log.Info("paste shortcut with nothing to paste");
            return;
        }

        var text = item.Item.Text;
        if (primaryType)
        {
            // The dominant type is whatever the item actually carries.
            text = item.Item.Text ?? item.Item.Url ?? item.Item.Html ?? item.Item.Color;
        }

        if (string.IsNullOrEmpty(text)) return;

        window?.Dispatcher.Invoke(() =>
        {
            GlobalKeyboardListener.Shared.BeginPasteSuppression();
            Clipboard.SetText(text);
            Log.Info($"pasted {text.Length} chars via shortcut");
        });
    }

    /// Pastes the most recent local or remote item, depending on which of the
    /// two "last" actions fired.
    private void PasteLatest(bool local)
    {
        var item = PasteStore.Shared.Items.FirstOrDefault(i => i.Remote != local);
        if (item?.Item.Text is { Length: > 0 } text)
        {
            GlobalKeyboardListener.Shared.BeginPasteSuppression();
            Clipboard.SetText(text);
            Log.Info($"pasted {(local ? "local" : "remote")} last via shortcut");
        }
    }
}
