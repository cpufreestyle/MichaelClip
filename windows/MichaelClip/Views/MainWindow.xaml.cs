using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Data;
using MichaelClip.Models;
using MichaelClip.Sync;
using MichaelClip.Theme;

namespace MichaelClip.Views;

public partial class MainWindow : Window
{
    private readonly CollectionViewSource view = new();
    private PasteType? selectedType;

    public PasteType? SelectedType
    {
        get => selectedType;
        set
        {
            selectedType = value;
            ApplyFilter(SearchBox?.Text ?? "");
        }
    }

    public TextBox? SearchBox { get; private set; }

    /// The paste the user has selected in the list, used by the paste
    /// shortcuts. Null when nothing is selected.
    public PasteData? SelectedItem { get; private set; }
    public ListBox? ClipboardList { get; set; }
    public UIElement? ClipboardEmpty { get; set; }
    public TextBlock? PairingCodeText { get; set; }
    public TextBox? PairingInput { get; set; }
    public Button? PairButton { get; set; }
    public StackPanel? DevicesPanel { get; set; }
    public StackPanel? PairedPanel { get; set; }
    public StackPanel? ShortcutRowsPanel { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        PasteStore.Shared.Changed += OnStoreChanged;

        AppName = Brand.AppName;
        Tagline = Brand.Tagline;
        VersionLine = $"{Brand.Version} ({Brand.Revision})";

        ThemeManager.Apply(this);
        Services.ShortcutActions.Shared.MainWindow = this;
        Loaded += (_, _) =>
        {
            ready = true;
            ApplyTitleBarColor();
            Navigate(NavClipboard);
            ReloadAll();
            StartRefreshTimer();
            ApplyStartupScreen();
        };
    }

    /// <summary>
    /// Keep the window chrome neutral like the macOS build instead of the
    /// system accent colour (Windows otherwise paints it magenta/purple).
    /// </summary>
    private void ApplyTitleBarColor()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var color = ((SolidColorBrush)FindResource("SurfaceBright")).Color;
            // DWMWA_CAPTION_COLOR = 35, COLORREF is 0x00BBGGRR.
            var value = (uint)(color.R | (color.G << 8) | (color.B << 16));
            NativeMethods.DwmSetWindowAttribute(hwnd, 35, ref value, sizeof(uint));

            // DWMWA_BORDER_COLOR = 34. Without it Windows 11 paints the frame
            // with the system accent colour, which showed up magenta.
            var outline = ((SolidColorBrush)FindResource("OutlineVariant")).Color;
            var border = (uint)(outline.R | (outline.G << 8) | (outline.B << 16));
            NativeMethods.DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(uint));
        }
        catch
        {
            // Older Windows versions ignore the attribute; the default chrome
            // is a harmless fallback.
        }
    }

    public string AppName { get; }
    public string Tagline { get; }
    public string VersionLine { get; }

    // Navigation labels bound by MainWindow.xaml. Previously the XAML bound
    // these names but the properties did not exist, so the rail rendered blank.
    public string ClipboardTab => L10n.ClipboardTab;
    public string DevicesTab => L10n.DevicesTab;
    public string SettingsTab => L10n.SettingsTab;
    public string ShareTab => L10n.ShareTab;
    public string AboutTab => L10n.AboutTab;

    // XAML sets IsChecked="True" on NavClipboard while the tree is still being
    // built, which raises OnNavChanged before ContentHost/NavClipboard fields
    // are assigned. Guard until the constructor has finished wiring things up.
    private bool ready;

    private Grid ContentGrid => ContentHost;

    private void OnNavChanged(object sender, RoutedEventArgs e)
    {
        if (ready && sender is RadioButton { IsChecked: true } nav)
        {
            Navigate(nav);
        }
    }

    private void Navigate(RadioButton nav)
    {
        ContentGrid.Children.Clear();
        ContentGrid.Children.Add(nav switch
        {
            _ when nav == NavDevices => Views.DevicesScreen(this),
            _ when nav == NavSettings => Views.SettingsScreen(this),
            _ when nav == NavShare => Views.ShareScreen(),
            _ when nav == NavAbout => Views.AboutScreen(),
            _ => Views.ClipboardScreen(this)
        });

        if (nav == NavClipboard)
        {
            ReloadClipboard();
        }
        else if (nav == NavDevices)
        {
            ReloadDevices();
        }
    }

    public void ReloadAll()
    {
        ReloadClipboard();
        ReloadDevices();
    }

    /// Reads --screen <name> from the command line once the window is up.
    private void ApplyStartupScreen()
    {
        var args = Environment.GetCommandLineArgs();
        Log.Info($"startup args: {string.Join(' ', args)}");
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--search")
            {
                Services.ShortcutActions.Shared.SearchWindow.ShowSearch();
                return;
            }
            if (args[i] == "--screen" && i + 1 < args.Length)
            {
                ShowScreen(args[i + 1]);
                return;
            }
        }
    }

    /// Opens a screen by name. Used by the --screen command line switch so a
    /// screenshot can target a page directly (and handy when scripting).
    public void ShowScreen(string name)
    {
        var nav = name.ToLowerInvariant() switch
        {
            "devices" => NavDevices,
            "settings" => NavSettings,
            "share" => NavShare,
            "about" => NavAbout,
            _ => NavClipboard
        };
        nav.IsChecked = true;
        Navigate(nav);
    }

    public void ReloadClipboard()
    {
        if (ClipboardList == null) return;

        // The store is a plain list, so refresh the view whenever it changes
        // rather than relying on collection-change notifications.
        view.Source = PasteStore.Shared.Items.Select(p => new PasteCardVm(p)).ToList();
        view.View.Filter = _ => true;
        ClipboardList.ItemsSource = view.View;
        view.View.Refresh();

        if (ClipboardEmpty != null)
        {
            ClipboardEmpty.Visibility = PasteStore.Shared.Items.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void OnStoreChanged()
    {
        Dispatcher.Invoke(() =>
        {
            ReloadClipboard();
            ApplyFilter(SearchBox?.Text ?? "");
        });
    }

    public void ApplyFilter(string query)
    {
        if (ClipboardList == null) return;

        var q = query?.Trim() ?? "";
        var type = selectedType;

        view.View.Filter = obj =>
        {
            if (obj is not PasteCardVm vm) return false;
            var data = vm.Data;
            if (type is { } t && data.Type != t) return false;
            if (q.Length == 0) return true;
            return (data.Item.Text?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                || (data.Item.Url?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                || (data.Item.Html?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
        };

        if (ClipboardEmpty != null)
        {
            ClipboardEmpty.Visibility = ClipboardList.Items.IsEmpty
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    public void FlashCopy() { /* reserved for a copy confirmation toast */ }

    /// Puts the caret in the search box, used by the show-search shortcut.
    public void FocusSearch()
    {
        SearchBox?.Focus();
        SearchBox?.SelectAll();
    }

    public void ReloadDevices()
    {
        if (DevicesPanel == null || PairedPanel == null) return;
        MdnsBrowser.Shared.ExpireScanned();
        DevicesPanel.Children.Clear();
        PairedPanel.Children.Clear();

        var header = new TextBlock
        {
            Text = L10n.Browsing + " _crosspasteService._tcp …",
            Style = (Style)Resources["Muted"],
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 8)
        };
        DevicesPanel.Children.Add(header);

        var discovered = MdnsBrowser.Shared.Devices
            .Concat(BroadcastDiscovery.Shared.Peers.Select(p => (MdnsBrowser.DiscoveredDevice?)null))
            .Where(d => d != null)
            .ToList();

        // Track ids *and* addresses: mDNS reports a device id while the UDP
            // path only knows a name, so comparing the two namespaces directly
            // let the same host appear twice.
            var seen = new HashSet<string>();
        var seenHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in MdnsBrowser.Shared.Devices)
        {
            if (!seen.Add(device.Id)) continue;
            var host = device.ResolvedHost ?? "";
            if (host.Length > 0) seenHosts.Add(host);
            var platform = device.Endpoint.EndpointInfo.Platform?.Name ?? "Unknown";
            DevicesPanel.Children.Add(DeviceRow(device.Endpoint.EndpointInfo.DeviceName, host,
                device.ResolvedPort, platform, device.Endpoint.AppInfo.AppInstanceId,
                device.Endpoint.EndpointInfo.DeviceId));
        }

        foreach (var peer in BroadcastDiscovery.Shared.Peers)
        {
            // Already listed via mDNS / scan when the name or address matches.
            if (seen.Contains(peer.Name) || seenHosts.Contains(peer.Host)) continue;
            seen.Add(peer.Name);
            seenHosts.Add(peer.Host);
            DevicesPanel.Children.Add(DeviceRow(peer.Name, peer.Host, peer.Port, "Unknown", "", "",
                peer.Port > 0 ? null : L10n.ResolvingPort));
        }

        if (DevicesPanel.Children.Count == 1)
        {
            DevicesPanel.Children.Add(new TextBlock
            {
                Text = L10n.NoDevices,
                Style = (Style)Resources["Muted"],
                Margin = new Thickness(0, 4, 0, 0)
            });
        }

        var remembered = KnownPeers.All;
        if (remembered.Count > 0)
        {
            PairedPanel.Children.Add(new TextBlock
            {
                Text = L10n.PairedDevices,
                Style = (Style)Resources["Muted"],
                FontSize = 11,
                Margin = new Thickness(0, 0, 0, 8)
            });

            foreach (var peer in remembered)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = $"{peer.DeviceName}  ·  {peer.Host}:{peer.Port}",
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                var send = new Button
                {
                    Content = L10n.SendClipboard,
                    Style = (Style)Resources["AccentButton"],
                    Margin = new Thickness(8, 0, 0, 0)
                };
                var h = peer.Host;
                var p = peer.Port;
                send.Click += async (_, _) => await PushToAsync(h, p);

                var forget = new Button { Content = L10n.Forget, Margin = new Thickness(6, 0, 0, 0) };
                var id = peer.DeviceId;
                forget.Click += (_, _) =>
                {
                    KnownPeers.Forget(id);
                    ReloadDevices();
                };

                Grid.SetColumn(label, 0);
                Grid.SetColumn(send, 1);
                Grid.SetColumn(forget, 2);
                row.Children.Add(label);
                row.Children.Add(send);
                row.Children.Add(forget);
                PairedPanel.Children.Add(row);
            }
        }
    }

    private Border DeviceRow(string name, string host, int port, string platform, string appId, string deviceId,
        string? portSuffix = null)
    {
        var card = new Border
        {
            Background = (Brush)Resources["SurfaceContainer"],
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // left: platform icon beside the name, like the macOS device row
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        var iconText = platform switch
        {
            "Windows" => "\uE7F4",   // Devices (desktop)
            "Android" => "\uE717",   // Phone
            "iOS" => "\uE717",       // Phone
            "macOS" => "\uE7F4",     // Devices
            _ => "\uE7F4"
        };
        left.Children.Add(new TextBlock
        {
            Text = iconText,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 18,
            Foreground = (Brush)Resources["Primary"],
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        });
        var textStack = new StackPanel();
        textStack.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold });
        textStack.Children.Add(new TextBlock
        {
            Text = portSuffix != null ? $"{host}:{portSuffix}" : $"{host}:{port}",
            Style = (Style)Resources["Muted"],
            FontSize = 11,
            Margin = new Thickness(0, 2, 0, 0)
        });
        left.Children.Add(textStack);
        left.VerticalAlignment = VerticalAlignment.Center;

        // right: status dot
        var statusText = portSuffix ?? (port > 0 ? "online" : "");
        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = port > 0 ? (Brush)Resources["Success"] : (Brush)Resources["Warning"],
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            ToolTip = port > 0 ? L10n.Online : L10n.ResolvingPort
        };

        // actions
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var select = new Button { Content = L10n.Pair };
        select.Click += (_, _) =>
        {
            if (PairingInput != null)
            {
                PairingInput.Text = "";
                PairingInput.Focus();
            }
            SelectedHost = host;
            SelectedPort = port;
            SelectedAppId = appId;
            SelectedDeviceId = deviceId;
        };
        actions.Children.Add(select);

        var send = new Button
        {
            Content = L10n.SendClipboard,
            Margin = new Thickness(6, 0, 0, 0),
            IsEnabled = port > 0
        };
        var h = host;
        var pt = port;
        send.Click += async (_, _) => await PushToAsync(h, pt);
        actions.Children.Add(send);

        Grid.SetColumn(left, 0);
        Grid.SetColumn(dot, 1);
        Grid.SetColumn(actions, 2);
        row.Children.Add(left);
        row.Children.Add(dot);
        row.Children.Add(actions);

        card.Child = row;
        return card;
    }

    private string SelectedHost = "";
    private int SelectedPort;
    private string SelectedAppId = "";
    private string SelectedDeviceId = "";

    public async void SubmitPairing()
    {
        if (PairingInput == null) return;
        var code = PairingInput.Text.Trim();
        if (code.Length != PairingCode.CodeLength)
        {
            MessageBox.Show(this, L10n.PairingCodeHint, Brand.AppName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrEmpty(SelectedHost))
        {
            MessageBox.Show(this, L10n.SelectDeviceFirst, Brand.AppName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (SelectedPort <= 0)
        {
            MessageBox.Show(this, L10n.PortNotReady, Brand.AppName,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PairButton?.SetValue(IsEnabledProperty, false);
        try
        {
            var token = await PairingClient.Shared.TrustAsync(
                SelectedHost, SelectedPort, code, SelectedAppId, SelectedDeviceId);

            MessageBox.Show(this,
                token != null ? L10n.Paired : (PairingClient.Shared.LastError ?? L10n.SendFailed),
                Brand.AppName, MessageBoxButton.OK,
                token != null ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            PairButton?.SetValue(IsEnabledProperty, true);
            ReloadDevices();
        }
    }

    private async System.Threading.Tasks.Task PushToAsync(string host, int port)
    {
        var latest = PasteStore.Shared.Items.FirstOrDefault();
        if (latest == null)
        {
            MessageBox.Show(this, L10n.NothingToSend, Brand.AppName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var ok = await SyncClient.PushPasteAsync(latest, host, port);
        MessageBox.Show(this, ok ? L10n.Sent : L10n.SendFailed, Brand.AppName,
            MessageBoxButton.OK,
            ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void StartRefreshTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            if (PairingCodeText != null && PairingCodeText.Text != PairingCode.Shared.Current)
            {
                PairingCodeText.Text = PairingCode.Shared.Current;
            }
            ReloadDevices();

            // mDNS and the UDP probe both need multicast/broadcast to survive
            // the access point. When it does not, fall back to a plain TCP
            // sweep of our own /24: once shortly after start, then each
            // minute. Skipped when the user turned subnet scan off.
            ticks++;
            if (SettingsStore.GetBool("subnetScan", true) && (ticks == 2 || ticks % 20 == 0))
            {
                _ = Sync.SubnetScanner.Shared.ScanAsync();
            }
        };
        timer.Start();
    }

    public void ApplyTheme()
    {
        ThemeManager.Apply(this);
        ApplyTitleBarColor();
    }

    }

internal static class NativeMethods
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    internal static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref uint value, int size);
}
