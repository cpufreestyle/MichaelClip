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

    /// Set by --shot-delay <seconds> with --shot: wait before capturing, so a
    /// state that appears after discovery (e.g. "service unreachable") can be
    /// reviewed without a person watching the screen.
    public static int ShotDelaySeconds { get; private set; }

    // Single-instance guard. Named across the whole machine, so a second copy
    // (manual double-click while one is already running, or the Startup-folder
    // shortcut firing at logon on top of an already-running instance) detects
    // the existing owner and exits instead of fighting over port 13129. A
    // globally-unique name avoids clashing with unrelated apps.
    private const string SingleInstanceMutexName =
        "Global\\MichaelClip.SingleInstance.6786D96C-B217-4FF4-96E0-4E657A9A183D";

    /// Signalled by a second launch so the instance that already owns the
    /// mutex brings its window forward. Without it a double-click while the
    /// app runs in the background looks exactly like "the app will not
    /// open": the new copy exits and nothing appears on screen.
    private const string ShowWindowEventName =
        "Global\\MichaelClip.ShowWindow.6786D96C-B217-4FF4-96E0-4E657A9A183D";

    private System.Threading.Mutex? _singleInstanceMutex;
    private System.Threading.EventWaitHandle? _showWindowEvent;
    private Services.TrayIconService? _trayIcon;

    /// The latest release we already told the user about. Stored so a start
    /// on every logon does not repeat the same balloon forever.
    private const string NotifiedUpdateKey = "updateNotifiedVersion";

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new System.Threading.Mutex(
            initiallyOwned: true, name: SingleInstanceMutexName, out var createdNew);

        if (!createdNew)
        {
            // An instance already owns the mutex: it has the port and clipboard
            // hook. Ask it to show its window, then quit so the running copy
            // stays the only one.
            Log.Warn("another instance is already running; asking it to show its window");
            SignalRunningInstance();
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Environment.Exit(0);
        }

        StartShowWindowListener();

        base.OnStartup(e);

        // A tray entry is the permanent way back to a window the user
        // minimised, so the app never looks like it failed to start.
        _trayIcon = new Services.TrayIconService();
        _trayIcon.Show();

        // Restore the persisted theme and language before any window loads.
        L10n.Load();
        Theme.ThemeManager.Load();

        DispatcherUnhandledException += (_, args) =>
        {
            // Log the full picture, not just Message. A TargetInvocationException
            // (reflection/dispatcher invoke) surfaces only the generic
            // "target of an invocation" text; the real cause hides in the stack
            // and the inner exception, so walk the whole chain.
            var sb = new System.Text.StringBuilder();
            var ex = args.Exception;
            for (var depth = 0; ex != null; depth++)
            {
                if (depth > 0) sb.Append(" --> ");
                sb.Append($"[{ex.GetType().Name}] {ex.Message}");
                if (ex.StackTrace != null) sb.Append(" | at ").Append(ex.StackTrace);
                ex = ex.InnerException;
            }
            Log.Error($"unhandled: {sb}");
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
            if (e.Args[i] == "--shot-delay" && int.TryParse(e.Args[i + 1], out var delay))
                ShotDelaySeconds = Math.Clamp(delay, 0, 120);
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

        // Update check is best effort: it runs well after startup, off the UI
        // thread, and never blocks or reports a successful launch. A balloon
        // is enough — an exe that updates itself while running would fail
        // because Windows locks the file, so we only point at the download.
        _trayIcon.OnCheckUpdates = () => _ = CheckForUpdatesAsync(showResult: true);
        if (e.Args.Any(a => a == "--check-update"))
        {
            // Self-test: check immediately, leave a machine-readable verdict
            // next to the settings, then quit. Lets a human verify the real
            // HTTP path without clicking through the UI.
            _ = Task.Run(async () =>
            {
                var result = await CheckForUpdatesAsync(showResult: false);
                var verdict = $"attempted={UpdateCheckAttempted}\n" +
                    $"available={result.Available}\nchecked={result.Checked}\n" +
                    $"version={result.Version}\nurl={result.DownloadUrl}\n";
                var path = System.IO.Path.Combine(
                    SettingsStore.ResolveDirectory(), "update-selftest.txt");
                try
                {
                    System.IO.Directory.CreateDirectory(SettingsStore.ResolveDirectory());
                    System.IO.File.WriteAllText(path, verdict);
                }
                catch (Exception ex) { Log.Warn($"update self-test write failed: {ex.Message}"); }
                Log.Info($"update check: {verdict.Replace('\n', ' ')}");
                _ = Dispatcher.InvokeAsync(() => Shutdown());
            });
        }
        else if (!e.Args.Any(a => a == "--shot"))
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(8));
                await CheckForUpdatesAsync(showResult: false);
            });
        }
    }

    /// Last result, so the About page can show it without another request.
    public static Services.UpdateInfo LastUpdateResult { get; private set; } = Services.UpdateInfo.None;

    /// False until the first check runs, so "never checked" is not confused
    /// with "checked and failed" on the About page.
    public static bool UpdateCheckAttempted { get; private set; }

    /// Checks GitHub for a newer release. With showResult=false only a new
    /// version that has not been announced yet produces a tray balloon;
    /// with true the About page also gets a visible result.
    public static async Task<Services.UpdateInfo> CheckForUpdatesAsync(bool showResult)
    {
        UpdateCheckAttempted = true;
        var result = await Services.UpdateChecker.CheckAsync(Brand.Version);
        LastUpdateResult = result;
        var app = Current as App;
        if (app is null) return result;

        // The scheduled check resumes on a pool thread; WPF and the tray icon
        // both need the UI thread.
        await app.Dispatcher.InvokeAsync(() =>
        {
            if (result.Available && SettingsStore.GetString(NotifiedUpdateKey) != result.Version)
            {
                app._trayIcon?.Notify(
                    L10n.UpdateBalloonTitle,
                    string.Format(L10n.UpdateBalloonText, result.Version));
                SettingsStore.Set(NotifiedUpdateKey, result.Version);
            }
            if (showResult) MichaelClip.Views.Views.RefreshUpdateRow();
        });
        return result;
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

        // Release the single-instance guard so a freshly launched copy can take
        // over immediately (e.g. right after a restart) without waiting on GC.
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;

        // Same for the show-window signal: the next launch must be able to
        // create it again.
        try { _showWindowEvent?.Set(); } catch { /* already disposed */ }
        _showWindowEvent?.Dispose();
        _showWindowEvent = null;

        _trayIcon?.Dispose();
        _trayIcon = null;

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

    /// Wakes the instance that already owns the mutex so it puts its window
    /// on screen. The event is the reliable path: the running copy receives
    /// the signal and calls ShowWindow itself, which also wins the Windows
    /// foreground lock. If the event does not exist yet — the owner may still
    /// be starting up — fall back to un-minimising its window directly.
    private static void SignalRunningInstance()
    {
        try
        {
            using var handle = System.Threading.EventWaitHandle.OpenExisting(ShowWindowEventName);
            handle.Set();
            return;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            Log.Warn("show-window event missing; falling back to the window itself");
        }
        catch (Exception ex)
        {
            Log.Warn($"show-window signal failed: {ex.Message}");
            return;
        }

        // Fallback: find the running copy's window and restore it. It may
        // not come to the foreground (another process owns the foreground),
        // but at least it is no longer stuck off-screen.
        NativeMethods.RestoreExistingInstance();
    }

    /// Waits for the show-window signal and brings the main window forward.
    /// Runs on a background thread; the window work is marshalled onto the
    /// dispatcher.
    private void StartShowWindowListener()
    {
        try
        {
            _showWindowEvent = new System.Threading.EventWaitHandle(
                false, System.Threading.EventResetMode.AutoReset, ShowWindowEventName);
        }
        catch (Exception ex)
        {
            Log.Warn($"could not create the show-window event: {ex.Message}");
            return;
        }

        var handle = _showWindowEvent;
        // Blocks on the handle on a background thread, then marshals the
        // window work onto the UI thread.
        _ = Task.Run(async () =>
        {
            while (true)
            {
                bool signalled;
                try
                {
                    signalled = await Task.Run(() => handle.WaitOne());
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                if (!signalled) continue;

                try
                {
                    await Dispatcher.InvokeAsync(() =>
                        Services.ShortcutActions.Shared.ShowMain());
                }
                catch (Exception ex)
                {
                    Log.Warn($"could not show the main window: {ex.Message}");
                }
            }
        });
    }
}
