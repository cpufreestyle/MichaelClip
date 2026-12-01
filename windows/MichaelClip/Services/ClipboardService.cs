using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Services;

// MARK: - Clipboard service, mirrors PasteboardService on macOS
// Watches the Windows clipboard and relays changes to paired devices. Text
// and images are captured; the image bytes are stored under the app's
// images/ directory and referenced by relative path, so the wire payload
// stays small and peers pull the bytes on demand via POST /pull/file.
//
// A copy usually carries several flavours at once (a screenshot also has a
// file promise), so images are checked before text, same as the macOS client.

public sealed class ClipboardService : IDisposable
{
    private static readonly Lazy<ClipboardService> Lazy = new(() => new ClipboardService());
    public static ClipboardService Shared => Lazy.Value;

    private System.Timers.Timer? timer;
    private string lastHash = "";
    private bool ownWrite;

    // Event-driven clipboard watching. Polling every 500 ms meant two
    // ContainsImage/GetText calls plus an MD5 of the whole text per second,
    // forever, even when the clipboard never changed. AddClipboardFormatListener
    // posts WM_CLIPBOARDUPDATE only on a real change, so an idle app costs
    // nothing. The timer below stays as a safety net when the listener cannot
    // be registered.
    private const int WmClipboardUpdate = 0x031D;
    private IntPtr listenerHwnd;
    private HwndSource? listenerSource;
    private DispatcherTimer? debounce;

    public bool IsEnabled { get; set; } = true;

    public void Start()
    {
        if (listenerSource != null || timer != null) return;

        try
        {
            var p = new HwndSourceParameters("MichaelClipClipboardListener")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            listenerSource = new HwndSource(p);
            listenerSource.AddHook(WndProc);
            listenerHwnd = listenerSource.Handle;
            if (!AddClipboardFormatListener(listenerHwnd))
            {
                throw new InvalidOperationException("AddClipboardFormatListener failed");
            }
            Log.Info("clipboard listener: event driven");
        }
        catch (Exception ex)
        {
            Log.Warn($"clipboard listener unavailable ({ex.Message}); falling back to polling");
            listenerSource?.Dispose();
            listenerSource = null;
            timer = new System.Timers.Timer(800) { AutoReset = true };
            timer.Elapsed += (_, _) => PollFromTimer();
            timer.Start();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate)
        {
            // A single copy can raise several updates (text + image formats),
            // so coalesce the burst before reading the clipboard once.
            if (debounce == null)
            {
                debounce = new DispatcherTimer(DispatcherPriority.Background)
                {
                    Interval = TimeSpan.FromMilliseconds(80)
                };
                debounce.Tick += (_, _) =>
                {
                    debounce!.Stop();
                    CaptureNow();
                };
            }
            debounce.Stop();
            debounce.Start();
        }
        return IntPtr.Zero;
    }

    /// Polling fallback: marshal to the STA UI thread and capture.
    private void PollFromTimer()
    {
        if (!IsEnabled) return;
        try
        {
            System.Windows.Application.Current?.Dispatcher.Invoke(CaptureNow);
        }
        catch
        {
            // Clipboard busy: the next tick retries.
        }
    }

    /// Reads the clipboard once on the UI thread and publishes a new paste.
    private void CaptureNow()
    {
        if (!IsEnabled || listenerSource == null && timer == null) return;

        PasteData? captured;
        string dedupKey;
        try
        {
            captured = CaptureFromClipboard(out dedupKey);
        }
        catch
        {
            return;
        }

        if (captured is null || dedupKey.Length == 0) return;
        if (ownWrite) { ownWrite = false; return; }

        // Deduplicate on the CONTENT: an image's stored path changes every
        // capture, so hashing the path would treat a static clipboard image as
        // new on every poll. Hashing the bytes keeps a fixed clipboard to one
        // entry.
        if (dedupKey == lastHash) return;
        lastHash = dedupKey;

        PasteStore.Shared.Add(captured);
        // Auto-sync: a fresh local copy goes to every paired device.
        PasteRelay.Shared.Forward(captured, DeviceIdentity.AppInstanceId);
    }

    /// Reads the clipboard once and builds the matching paste, image first.
    /// Skips content that matches the last capture so a static clipboard does
    /// not keep writing new image files on every poll.
    private PasteData? CaptureFromClipboard(out string dedupKey)
    {
        dedupKey = "";
        if (Clipboard.ContainsImage())
        {
            var image = Clipboard.GetImage();
            if (image != null)
            {
                var png = EncodePng(image);
                if (png is { Length: > 0 })
                {
                    dedupKey = PasteItem.HashOf(Convert.ToBase64String(png));
                    if (dedupKey == lastHash) return null;
                    return BuildImagePaste(png, dedupKey);
                }
            }
        }

        var text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
        if (string.IsNullOrEmpty(text)) return null;

        var hash = PasteItem.HashOf(text);
        dedupKey = hash;
        if (dedupKey == lastHash) return null;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new PasteData
        {
            Id = now,
            AppInstanceId = DeviceIdentity.AppInstanceId,
            Favorite = false,
            Item = new PasteItem
            {
                Hash = hash,
                Size = text.Length,
                Text = text
            },
            Type = PasteType.Text,
            Source = DeviceIdentity.DeviceName,
            Size = text.Length,
            Hash = hash,
            CreateTime = now,
            Remote = false
        };
    }

    /// Encodes a WPF bitmap to PNG and writes it under images/ with the same
    /// folder layout the macOS client uses: images/{appInstanceId}/{day}/{id}/.
    private PasteData? BuildImagePaste(byte[] png, string contentHash)
    {
        try
        {
            var instance = DeviceIdentity.AppInstanceId;
            var day = DateTime.Now.ToString("yyyy-MM-dd");
            var id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var fileName = Guid.NewGuid().ToString("D").ToUpperInvariant() + ".png";
            var relative = $"{instance}/{day}/{id}/{fileName}";

            var dir = Path.Combine(SettingsStore.ResolveDirectory(), "images", instance, day, id.ToString());
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, fileName), png);

            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var item = new PasteItem
            {
                Hash = PasteItem.HashOf(relative),
                Size = png.LongLength,
                RelativePathList = new List<string> { relative },
                BasePath = "images",
                Count = 1,
                FileInfoTreeMap = new Dictionary<string, FileInfoTree>
                {
                    [fileName] = new()
                    {
                        Name = fileName,
                        Type = "file",
                        Size = png.LongLength,
                        Hash = contentHash
                    }
                },
                Identifiers = "image/x-java-image"
            };

            Log.Info($"captured image {relative} ({png.LongLength} B)");
            return new PasteData
            {
                Id = now,
                AppInstanceId = instance,
                Favorite = false,
                Item = item,
                Type = PasteType.Image,
                Source = DeviceIdentity.DeviceName,
                Size = png.LongLength,
                Hash = item.Hash,
                CreateTime = now,
                SearchContent = fileName,
                Remote = false
            };
        }
        catch (Exception ex)
        {
            Log.Warn($"image capture failed: {ex.Message}");
            return null;
        }
    }

    /// Writes a remote item into the system clipboard when the relay setting
    /// is on, so the user can paste immediately without opening the app.
    public void WriteToClipboard(PasteItem item)
    {
        if (item.IsFileBacked && item.BasePath == "images")
        {
            var rel = item.RelativePathList![0];
            var bytes = ReadLocalImage(rel);
            if (bytes is null) return;
            var contentHash = PasteItem.HashOf(Convert.ToBase64String(bytes));
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                ownWrite = true;
                var image = DecodeImage(bytes);
                if (image != null)
                {
                    Clipboard.SetImage(image);
                    lastHash = contentHash;
                }
            });
            return;
        }

        if (item.Text is null) return;
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            ownWrite = true;
            Clipboard.SetText(item.Text);
            lastHash = PasteItem.HashOf(item.Text);
        });
    }

    /// Reads an image previously stored under images/ (local capture or a
    /// fetched remote item). Returns null when the bytes are not local yet.
    public static byte[]? ReadLocalImage(string relativePath)
    {
        try
        {
            var path = Path.Combine(SettingsStore.ResolveDirectory(), "images", relativePath);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch
        {
            return null;
        }
    }

    /// Saves bytes fetched from a peer under images/ so the local copy can be
    /// relayed and pasted without refetching. Best-effort: never throws.
    public static void StoreRemoteImage(string relativePath, byte[] bytes)
    {
        try
        {
            var path = Path.Combine(SettingsStore.ResolveDirectory(), "images", relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        catch (Exception ex)
        {
            Log.Warn($"store remote image failed: {ex.Message}");
        }
    }

    private static byte[]? EncodePng(System.Windows.Media.ImageSource source)
    {
        try
        {
            if (source is not System.Windows.Media.Imaging.BitmapSource bitmap) return null;
            using var ms = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage? DecodeImage(byte[] bytes)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    public void Stop()
    {
        timer?.Stop();
        timer?.Dispose();
        timer = null;

        debounce?.Stop();
        debounce = null;

        if (listenerHwnd != IntPtr.Zero)
        {
            RemoveClipboardFormatListener(listenerHwnd);
            listenerHwnd = IntPtr.Zero;
        }
        listenerSource?.RemoveHook(WndProc);
        listenerSource?.Dispose();
        listenerSource = null;
    }

    public void Dispose() => Stop();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
