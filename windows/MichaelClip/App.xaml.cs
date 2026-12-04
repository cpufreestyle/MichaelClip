using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MichaelClip.Models;
using MichaelClip.Sync;
using MichaelClip.Views;

namespace MichaelClip;

public partial class App : Application
{
    /// Set by --shot <path>: the main window saves itself as a PNG, then quits.
    public static string? ShotPath { get; private set; }

    /// Set by --scroll-end with --shot: scroll the page to the bottom before
    /// capturing, so a section far down the page can be checked visually.
    public static bool ShotScrollEnd { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Restore the persisted theme and language before any window loads.
        L10n.Load();
        Theme.ThemeManager.Load();

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error($"unhandled: {args.Exception}");
            args.Handled = true;
        };

        SyncServer.Shared.OnRemoteItemAccepted = item =>
        {
            if (SettingsStore.GetBool("enableRelay", true))
            {
                Services.ClipboardService.Shared.WriteToClipboard(item);
            }
        };
        // HttpListener.Start() can block on first use of a URL prefix: Windows
        // has to create the reservation, and without an elevated process the
        // "+:" prefix either needs a pre-created ACL reservation or the call
        // stalls. Running it inline froze the whole UI thread here, which the
        // user saw as a window stuck on a spinner. Everything that talks to
        // the network is started off the dispatcher so a slow or blocked
        // listener can never freeze the window.
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                SyncServer.Shared.Start();
            }
            catch (Exception ex)
            {
                Log.Error($"sync server start failed: {ex.Message}");
            }
            finally
            {
                // The remaining services are safe on the UI thread, but they
                // run after the server so the advertised port is already known.
                // Discovery can be turned off in Settings → Network.
                Dispatcher.InvokeAsync(() =>
                {
                    if (SettingsStore.GetBool("discovery", true))
                    {
                        // The responder makes this machine discoverable. Windows
                        // never registers _crosspasteService._tcp through the OS,
                        // so without it no other platform finds us in their device list.
                        MdnsResponder.Shared.Start();
                        MdnsBrowser.Shared.Start();
                        BroadcastDiscovery.Shared.Start();
                    }
                    Services.ClipboardService.Shared.Start();
                }, DispatcherPriority.Background);
            }
        });

        if (e.Args.Length >= 2 && e.Args[0] == "--send")
        {
            var filePath = e.Args[1];
            _ = System.Threading.Tasks.Task.Run(() => SendFileFromCommandLine(filePath));
        }

        // Dev aid: --shot <png> renders the window once and exits, so a change
        // to the visual tree can be reviewed (or diffed) without a person at
        // the keyboard. Combined with --screen <name> it captures any page.
        for (var i = 0; i + 1 < e.Args.Length; i++)
        {
            if (e.Args[i] == "--shot") ShotPath = e.Args[i + 1];
        }
        // A bare flag: parsed separately, because the loop above only looks at
        // arguments that are followed by a value.
        ShotScrollEnd = e.Args.Any(a => a == "--scroll-end");

        
        // Global shortcuts. Started after the server so a failed hook does not
        // stop sync from working: the listener reports the failure and the app
        // keeps running without shortcuts.
        try
        {
            Services.GlobalKeyboardListener.Shared.ActionTriggered += Services.ShortcutActions.Shared.Run;
            Services.GlobalKeyboardListener.Shared.Start();
        }
        catch (Exception ex)
        {
            Log.Error($"global keyboard listener unavailable: {ex.Message}");
        }
    }

    // ---- Paste card context menu / share handlers (DataTemplate in App.xaml) ----
    private void CopyPaste_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: PasteCardVm vm })
        {
            // Route through the service so image items are written as images
            // and the self-write is suppressed (no duplicate on the list).
            Services.ClipboardService.Shared.WriteToClipboard(vm.Data.Item);
            (MainWindow as MainWindow)?.FlashCopy();
        }
    }

    private void DeletePaste_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: PasteCardVm vm })
        {
            PasteStore.Shared.Remove(vm.Id);
            (MainWindow as MainWindow)?.ReloadClipboard();
        }
    }

    private void FavoritePaste_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: PasteCardVm vm })
        {
            vm.Data.Favorite = !vm.Data.Favorite;
            (MainWindow as MainWindow)?.ReloadClipboard();
        }
    }

    private void SharePaste_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PasteCardVm vm })
        {
            foreach (var peer in KnownPeers.All)
            {
                _ = SyncClient.PushPasteAsync(vm.Data, peer.Host, peer.Port);
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // The store writes on a debounce; flush so the last copy survives a
        // quit that happens inside that window.
        PasteStore.Shared.Flush();
        MdnsResponder.Shared.Stop();
        SyncServer.Shared.Stop();
        MdnsBrowser.Shared.Stop();
        BroadcastDiscovery.Shared.Stop();
        Services.ClipboardService.Shared.Stop();
        Services.GlobalKeyboardListener.Shared.Stop();
        base.OnExit(e);
    }

    public static void SendFileFromCommandLine(string filePath)
    {
        try
        {
            if (!System.IO.File.Exists(filePath)) return;
            var info = new System.IO.FileInfo(filePath);
            var filesDir = System.IO.Path.Combine(SettingsStore.ResolveDirectory(), "files");
            System.IO.Directory.CreateDirectory(filesDir);
            var destName = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{info.Name}";
            var destPath = System.IO.Path.Combine(filesDir, destName);
            System.IO.File.Copy(filePath, destPath, true);

            var rel = $"files/{destName}";
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var hash = Models.PasteItem.HashOf(rel);
            var item = new Models.PasteItem
            {
                Hash = hash,
                Size = info.Length,
                Text = $"[文件] {info.Name} ({info.Length} B)",
                RelativePathList = new System.Collections.Generic.List<string> { rel },
                BasePath = "files"
            };
            var data = new Models.PasteData
            {
                Id = now,
                AppInstanceId = DeviceIdentity.AppInstanceId,
                Favorite = false,
                Item = item,
                Type = Models.PasteType.File,
                Source = DeviceIdentity.DeviceName,
                Size = info.Length,
                Hash = hash,
                CreateTime = now,
                SearchContent = info.Name,
                Remote = false
            };
            PasteStore.Shared.Add(data);
            PasteRelay.Shared.Forward(data, DeviceIdentity.AppInstanceId);
        }
        catch (Exception ex)
        {
            Log.Warn($"SendFileFromCommandLine failed: {ex.Message}");
        }
    }
}
