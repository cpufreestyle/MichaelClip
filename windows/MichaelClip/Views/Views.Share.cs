using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// Share screen: send the current clipboard to a peer, invite via pairing code.
// Split out of Views.cs without changing any behaviour.
internal static partial class Views
{
    // Mirrors ShareContentView in macos/MichaelClip/Views/DevicesViews.swift.
    public static UIElement ShareScreen()
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new StackPanel();

        // ---- header ----
        var header = new StackPanel { Margin = new Thickness(22, 18, 22, 4) };
        header.Children.Add(new TextBlock
        {
            Text = L10n.ShareTab,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["OnSurface"]
        });
        header.Children.Add(new TextBlock
        {
            Text = L10n.ShareSubtitle,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });
        root.Children.Add(header);

        // ---- card 1: send the current clipboard to a paired device ----
        var sendCard = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceContainer"],
            BorderBrush = (Brush)Application.Current.Resources["OutlineVariant"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(20, 12, 20, 0)
        };
        var sendPanel = new StackPanel();
        sendPanel.Children.Add(new TextBlock
        {
            Text = L10n.SendCurrent,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["OnSurface"]
        });

        var latest = PasteStore.Shared.Latest();
        sendPanel.Children.Add(new TextBlock
        {
            Text = latest == null ? L10n.NoPasteboardActivity : new PasteCardVm(latest).Title,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 12),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });

        var actionRow = new StackPanel { Orientation = Orientation.Horizontal };
        var devices = KnownPeers.All;
        var target = new ComboBox { MinWidth = 200, ItemsSource = new List<string>() };
        foreach (var peer in devices)
        {
            ((List<string>)target.ItemsSource!).Add($"{peer.DeviceName} · {peer.Host}");
        }
        if (devices.Count > 0) target.SelectedIndex = 0;
        else target.IsEnabled = false;

        var sendBtn = new Button
        {
            Content = L10n.SendClipboard,
            Style = (Style)Application.Current.Resources["AccentButton"],
            Margin = new Thickness(10, 0, 0, 0),
            IsEnabled = devices.Count > 0 && latest != null
        };
        var status = new TextBlock
        {
            FontSize = 12,
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        sendBtn.Click += async (_, _) =>
        {
            var index = target.SelectedIndex;
            if (index < 0 || index >= devices.Count) return;
            var peer = devices[index];
            sendBtn.IsEnabled = false;
            status.Text = L10n.Sending;
            var ok = await SyncClient.PushPasteAsync(latest!, peer.Host, peer.Port);
            status.Text = ok ? L10n.Sent : L10n.SendFailed;
            status.Foreground = (Brush)Application.Current.Resources[
                ok ? "Success" : "Error"];
            sendBtn.IsEnabled = true;
        };

        actionRow.Children.Add(target);
        actionRow.Children.Add(sendBtn);
        actionRow.Children.Add(status);

        if (devices.Count == 0)
        {
            // An empty disabled dropdown reads as broken; say what to do
            // instead.
            target.Visibility = Visibility.Collapsed;
            sendBtn.Visibility = Visibility.Collapsed;
            sendPanel.Children.Add(new TextBlock
            {
                Text = L10n.NoPairedDeviceHint,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
            });
        }
        else
        {
            sendPanel.Children.Add(actionRow);
        }
        sendCard.Child = sendPanel;
        root.Children.Add(sendCard);

        // ---- card 2: invite another device with this machine's code ----
        var codeCard = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceContainer"],
            BorderBrush = (Brush)Application.Current.Resources["OutlineVariant"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(20, 12, 20, 0)
        };
        var codeGrid = new Grid();
        codeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        codeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var codeLeft = new StackPanel();
        codeLeft.Children.Add(new TextBlock
        {
            Text = L10n.LocalPairingCode,
            FontSize = 12,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });
        codeLeft.Children.Add(new TextBlock
        {
            Text = PairingCode.Shared.Current,
            FontFamily = new FontFamily("Consolas, Cascadia Mono"),
            FontSize = 26,
            FontWeight = FontWeights.Light,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = (Brush)Application.Current.Resources["OnSurface"]
        });
        codeLeft.Children.Add(new TextBlock
        {
            Text = L10n.InviteHint,
            FontSize = 11,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });
        Grid.SetColumn(codeLeft, 0);

        var copyBtn = new Button
        {
            Content = L10n.CopyCode,
            VerticalAlignment = VerticalAlignment.Center
        };
        copyBtn.Click += (_, _) =>
        {
            try
            {
                System.Windows.Clipboard.SetText(PairingCode.Shared.Current);
                copyBtn.Content = L10n.Copied;
            }
            catch
            {
                // Clipboard busy: nothing to do.
            }
        };
        Grid.SetColumn(copyBtn, 1);
        codeGrid.Children.Add(codeLeft);
        codeGrid.Children.Add(copyBtn);
        codeCard.Child = codeGrid;
        root.Children.Add(codeCard);

        // ---- footer: repository ----
        var link = new TextBlock
        {
            Text = Brand.Repository,
            FontSize = 12,
            Margin = new Thickness(22, 14, 22, 18),
            Cursor = Cursors.Hand,
            Foreground = (Brush)Application.Current.Resources["Primary"]
        };
        link.MouseLeftButtonUp += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "https://" + Brand.Repository) { UseShellExecute = true });
            }
            catch { /* no browser available */ }
        };
        root.Children.Add(link);

        scroll.Content = root;
        return scroll;
    }
}
