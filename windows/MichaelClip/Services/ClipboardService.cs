using System.Runtime.InteropServices;
using System.Windows;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Services;

// MARK: - Clipboard service, mirrors PasteboardService on macOS
// Watches the Windows clipboard for text changes and relays them to paired
// devices. Only text is captured: images and files would need extra format
// handling that the other platforms do not exercise in this build.

public sealed class ClipboardService : IDisposable
{
    private static readonly Lazy<ClipboardService> Lazy = new(() => new ClipboardService());
    public static ClipboardService Shared => Lazy.Value;

    private System.Timers.Timer? timer;
    private string lastHash = "";
    private bool ownWrite;

    public bool IsEnabled { get; set; } = true;

    public void Start()
    {
        if (timer != null) return;
        timer = new System.Timers.Timer(500) { AutoReset = true };
        timer.Elapsed += (_, _) => Poll();
        timer.Start();
    }

    private void Poll()
    {
        if (!IsEnabled) return;

        string? text = null;
        try
        {
            // Must run on the UI thread: the clipboard is an STA resource.
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            });
        }
        catch
        {
            return;
        }

        if (string.IsNullOrEmpty(text)) return;
        if (ownWrite) { ownWrite = false; return; }

        var hash = PasteItem.HashOf(text);
        if (hash == lastHash) return;
        lastHash = hash;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var data = new PasteData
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

        PasteStore.Shared.Add(data);
        // Auto-sync: a fresh local copy goes to every paired device.
        PasteRelay.Shared.Forward(data, DeviceIdentity.AppInstanceId);
    }

    /// Writes a remote item into the system clipboard when the relay setting
    /// is on, so the user can paste immediately without opening the app.
    public void WriteToClipboard(PasteItem item)
    {
        if (item.Text is null) return;
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            ownWrite = true;
            Clipboard.SetText(item.Text);
            lastHash = PasteItem.HashOf(item.Text);
        });
    }

    public void Stop()
    {
        timer?.Stop();
        timer?.Dispose();
        timer = null;
    }

    public void Dispose() => Stop();
}
