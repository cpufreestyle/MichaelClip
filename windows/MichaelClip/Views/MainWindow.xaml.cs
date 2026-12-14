using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Data;
using MichaelClip.Models;
using MichaelClip.Sync;
using MichaelClip.Theme;

namespace MichaelClip.Views;

public partial class MainWindow : Window
{
    private readonly CollectionViewSource view = new();

    /// Live card collection bound to the list. Kept in sync by id so the
    /// ListBox keeps its scroll offset and containers across updates.
    private readonly System.Collections.ObjectModel.ObservableCollection<PasteCardVm> cards = new();
    private readonly Dictionary<long, PasteCardVm> cardCache = new();

    private PasteType? selectedType;

    /// Signature of what the device screen currently shows, so the refresh
    /// path can skip rebuilding an unchanged list.
    private string deviceSignature = "";

    /// Coalesces bursts of discovery events into one render.
    private readonly System.Windows.Threading.DispatcherTimer deviceReloadDebounce = new()
    {
        Interval = TimeSpan.FromMilliseconds(160)
    };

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

    // Diagnosis widgets on the device page. Null while that page is not built.
    public TextBox? DiagnoseInput { get; set; }
    public TextBox? DiagnoseOutput { get; set; }
    public Button? DiagnoseButton { get; set; }

    /// Result line under the pairing row on the device page.
    public TextBlock? PairStatus { get; set; }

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
        view.Source = cards;
        view.View.Filter = FilterCard;

        // Discovery pushes instead of being polled: the mDNS browser and the
        // UDP prober both raise a change event, and the list renders once per
        // burst rather than on a fixed timer.
        MdnsBrowser.Shared.DevicesChanged += OnDevicesChanged;
        BroadcastDiscovery.Shared.PeersChanged += OnDevicesChanged;
        deviceReloadDebounce.Tick += (_, _) =>
        {
            deviceReloadDebounce.Stop();
            ReloadDevices();
        };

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

            if (App.ShotPath is { Length: > 0 } shot)
            {
                // One layout pass after the screen switch, then dump the window
                // to PNG and quit. Used by the UI checks, see --shot. An
                // optional delay lets time-dependent states settle first
                // (e.g. the failed port sweep that flips a row to "unreachable").
                if (App.ShotDelaySeconds > 0)
                {
                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        await System.Threading.Tasks.Task.Delay(
                            TimeSpan.FromSeconds(App.ShotDelaySeconds));
                        Dispatcher.Invoke(() => { ReloadDevices(force: true); CaptureTo(shot); });
                    });
                }
                else
                {
                    Dispatcher.BeginInvoke(new Action(() => CaptureTo(shot)),
                        System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }
            }
        };
    }

    /// Renders the window to a PNG. Only reachable via --shot <path>.
    private void CaptureTo(string path)
    {
        // A page can be taller than the window; --scroll-end jumps to the
        // bottom so sections like the shortcut list can be checked the same way.
        if (App.ShotScrollEnd)
        {
            var scroller = FindScrollViewer(this);
            if (scroller != null)
            {
                scroller.ScrollToEnd();
                UpdateLayout();
            }
        }
        WindowShot.Save(this, path);
        Application.Current.Shutdown();
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer found) return found;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } hit) return hit;
        }
        return null;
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
            // A fresh screen means a fresh panel: clear the signature so the
            // list is drawn even though the underlying devices did not change.
            deviceSignature = "";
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
                // --shot with --search targets the search popup, so the filter
                // bar can be checked the same way the screens are.
                if (App.ShotPath is { Length: > 0 } searchShot)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        WindowShot.Save(Services.ShortcutActions.Shared.SearchWindow, searchShot);
                        Application.Current.Shutdown();
                    }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }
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

        // The card list is kept as a live collection and synced by id: the old
        // version rebuilt every PasteCardVm and replaced the whole ItemsSource
        // on each copy, which reset the scroll position, destroyed the
        // containers and allocated 500 objects per keystroke of clipboard use.
        ClipboardList.ItemsSource = view.View;
        SyncCards(PasteStore.Shared.All());

        if (ClipboardEmpty != null)
        {
            ClipboardEmpty.Visibility = cards.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    /// Turns the store snapshot into the minimum set of collection edits.
    private void SyncCards(List<PasteData> source)
    {
        var live = new HashSet<long>(source.Count);
        foreach (var p in source) live.Add(p.Id);

        for (var i = cards.Count - 1; i >= 0; i--)
        {
            if (live.Contains(cards[i].Id)) continue;
            cardCache.Remove(cards[i].Id);
            cards.RemoveAt(i);
        }

        for (var i = 0; i < source.Count; i++)
        {
            var data = source[i];
            if (cardCache.TryGetValue(data.Id, out var vm) && vm.CreatedAt != data.CreateTime)
            {
                // Same id, newer timestamp: the row moved back to the top, so
                // its cached "3 分钟前" text has to be rebuilt.
                cards.Remove(vm);
                cardCache.Remove(data.Id);
                vm = null;
            }

            if (vm == null)
            {
                vm = new PasteCardVm(data);
                cardCache[data.Id] = vm;
            }

            var current = cards.IndexOf(vm);
            if (current == i) continue;
            if (current >= 0) cards.Move(current, i);
            else cards.Insert(i, vm);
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
        if (q == filterQuery && filterType == selectedType) return;
        filterQuery = q;
        filterType = selectedType;

        // One predicate instance reused by the view instead of a fresh lambda
        // closure per keystroke, and no needless Refresh when nothing changed.
        view.View.Filter = FilterCard;

        if (ClipboardEmpty != null)
        {
            ClipboardEmpty.Visibility = ClipboardList.Items.IsEmpty
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private string filterQuery = "";
    private PasteType? filterType;

    private bool FilterCard(object obj)
    {
        if (obj is not PasteCardVm vm) return false;
        var data = vm.Data;
        if (filterType is { } t && data.Type != t) return false;
        if (filterQuery.Length == 0) return true;
        return data.Matches(filterQuery);
    }

    public void FlashCopy() { /* reserved for a copy confirmation toast */ }

    /// Puts the caret in the search box, used by the show-search shortcut.
    public void FocusSearch()
    {
        SearchBox?.Focus();
        SearchBox?.SelectAll();
    }

    /// Snapshot of everything the device screen renders. Comparing it against the
    /// last render is far cheaper than rebuilding the tree, and it keeps the
    /// scroll position and hover state intact while nothing changes.
    private string DeviceListSignature()
    {
        var sb = new System.Text.StringBuilder(256);
        foreach (var d in MdnsBrowser.Shared.Devices)
        {
            sb.Append(d.Id).Append('|')
              .Append(d.ResolvedHost).Append('|')
              .Append(d.ResolvedPort).Append('|')
              .Append(d.Endpoint.EndpointInfo.DeviceName).Append('|')
              .Append(d.Endpoint.EndpointInfo.Platform?.Name).Append('\n');
        }
        foreach (var p in BroadcastDiscovery.Shared.Peers)
        {
            sb.Append("udp:").Append(p.Name).Append('|').Append(p.Host).Append('|').Append(p.Port)
              .Append('|').Append(p.ResolveFailed).Append('\n');
        }
        foreach (var k in KnownPeers.All)
        {
            sb.Append("known:").Append(k.DeviceId).Append('|').Append(k.Host).Append('|').Append(k.Port).Append('\n');
        }
        return sb.ToString();
    }

    /// Runs the on-demand probe for one address and streams the report into the
    /// text box under the device list. Results appear line by line so a slow
    /// (filtered) host does not look like a frozen UI.
    public async Task RunDiagnosticsAsync()
    {
        if (DiagnoseInput == null || DiagnoseOutput == null) return;

        var host = (DiagnoseInput.Text ?? "").Trim();
        if (host.Length == 0)
        {
            DiagnoseOutput.Visibility = Visibility.Visible;
            DiagnoseOutput.Text = L10n.DiagnoseNeedAddress;
            return;
        }

        var button = DiagnoseButton;
        if (button != null) button.IsEnabled = false;
        DiagnoseOutput.Visibility = Visibility.Visible;
        DiagnoseOutput.Text = $"{L10n.Diagnosing} {host} …";

        try
        {
            var report = await NetDiagnostics.ReportAsync(host);
            DiagnoseOutput.Text = report;
            Log.Info($"diagnosis {host}: {(report.Contains("MichaelClip 同步服务") ? "mc-found" : "no-mc")}");
        }
        catch (Exception ex)
        {
            DiagnoseOutput.Text = $"诊断失败：{ex.Message}";
            Log.Warn($"diagnosis failed: {ex.Message}");
        }
        finally
        {
            if (button != null) button.IsEnabled = true;
        }
    }

    /// Raised from discovery threads; marshal once and coalesce.
    private void OnDevicesChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnDevicesChanged));
            return;
        }
        if (DevicesPanel == null) return;   // not on the devices page
        deviceReloadDebounce.Stop();
        deviceReloadDebounce.Start();
    }

    public void ReloadDevices(bool force = false)
    {
        if (DevicesPanel == null || PairedPanel == null) return;

        // The refresh timer used to rebuild both panels every three seconds,
        // which allocated a full visual tree (and four event handlers per row)
        // each tick. Render only when the observable state actually changed.
        var signature = DeviceListSignature();
        if (!force && signature == deviceSignature) return;
        deviceSignature = signature;

        MdnsBrowser.Shared.ExpireScanned();
        DevicesPanel.Children.Clear();
        PairedPanel.Children.Clear();

        var header = new TextBlock
        {
            Text = L10n.Browsing + "   _crosspasteService._tcp",
            FontSize = 11,
            // Explicit colours rather than the shared "Muted" style: a style
            // looked up through Resources on the window does not resolve here,
            // and a null Style reset the text to the default size.
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
            Margin = new Thickness(0, 2, 0, 8)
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
                peer.Port > 0 ? null : peer.ResolveFailed ? L10n.PortUnreachable : L10n.ResolvingPort,
                peer.ResolveFailed));
        }

        if (DevicesPanel.Children.Count == 1)
        {
            DevicesPanel.Children.Add(new TextBlock
            {
                Text = L10n.NoDevices,
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
                Margin = new Thickness(2, 4, 0, 8)
            });
        }

        var remembered = KnownPeers.All;
        if (remembered.Count > 0)
        {
            PairedPanel.Children.Add(new TextBlock
            {
                Text = L10n.PairedDevices,
                FontSize = 11,
                Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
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
                    Style = (Style)Application.Current.Resources["AccentButton"],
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
                    ReloadDevices(force: true);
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
        string? portSuffix = null, bool resolveFailed = false)
    {
        var card = new Border
        {
            Background = (Brush)Resources["SurfaceContainer"],
            BorderBrush = (Brush)Resources["OutlineVariant"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var row = new Grid();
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
        var icon = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            Background = (Brush)Resources["PrimaryContainer"],
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = iconText,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 16,
                Foreground = (Brush)Resources["Primary"],
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        left.Children.Add(icon);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = name,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        // Address line: host and port read as one unit; while the port is still
        // being resolved the old code produced "172.16.20.249:正在解析端口…",
        // which looked like a broken address.
        var address = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        address.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = port > 0 ? (Brush)Resources["Success"]
                : resolveFailed ? (Brush)Resources["Error"] : (Brush)Resources["Warning"],
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            ToolTip = port > 0 ? L10n.Online : resolveFailed ? L10n.PortUnreachable : L10n.ResolvingPort
        });
        address.Children.Add(new TextBlock
        {
            Text = port > 0 ? $"{host}:{port}" : $"{host} · {(portSuffix ?? L10n.ResolvingPort)}",
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        });
        textStack.Children.Add(address);
        left.Children.Add(textStack);

        // actions
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (resolveFailed)
        {
            // The peer answers UDP but its sync HTTP service is unreachable.
            // Pairing/sending cannot work, so do not leave two dead buttons —
            // offer the two actions that actually help: diagnose (fills the
            // diagnosis box and runs the port probe) and a manual retry.
            var diagnose = new Button
            {
                Content = L10n.Diagnose,
                Padding = new Thickness(12, 5, 12, 5),
                ToolTip = L10n.DiagnoseHint
            };
            diagnose.Click += async (_, _) =>
            {
                if (DiagnoseInput != null) DiagnoseInput.Text = host;
                await RunDiagnosticsAsync();
            };
            actions.Children.Add(diagnose);

            var retry = new Button
            {
                Content = L10n.RetryResolve,
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(12, 5, 12, 5)
            };
            var peerNameForRetry = name;
            retry.Click += (_, _) => BroadcastDiscovery.Shared.RetryResolve(peerNameForRetry);
            actions.Children.Add(retry);
        }
        else
        {
            var select = new Button
            {
                Content = L10n.Pair,
                Padding = new Thickness(12, 5, 12, 5),
                Visibility = port > 0 ? Visibility.Visible : Visibility.Collapsed
            };
            var selectButton = select;
            selectButton.Click += (_, _) => BeginPairingFor(host, port, appId, deviceId);
            actions.Children.Add(selectButton);

            // A push to an unpaired device is rejected with 403, so do not offer a
            // button that can only fail: label it for what it does and route it to
            // the pairing box instead.
            var paired = port > 0 && !string.IsNullOrEmpty(KnownPeers.TokenFor(host, port));
            var send = new Button
            {
                Content = paired ? L10n.SendClipboard : L10n.PairThenSend,
                Margin = new Thickness(6, 0, 0, 0),
                Padding = new Thickness(12, 5, 12, 5),
                IsEnabled = port > 0,
                ToolTip = paired ? null : L10n.PairThenSendHint
            };
            var h = host;
            var pt = port;
            send.Click += async (_, _) =>
            {
                if (paired)
                {
                    await PushToAsync(h, pt);
                }
                else
                {
                    BeginPairingFor(h, pt, appId, deviceId);
                    MessageBox.Show(this, string.Format(L10n.PairRequiredFirst, h), Brand.AppName,
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            };
            actions.Children.Add(send);
        }

        Grid.SetColumn(left, 0);
        Grid.SetColumn(actions, 1);
        row.Children.Add(left);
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
            SetPairStatus(L10n.PairingCodeHint, false);
            return;
        }

        if (string.IsNullOrEmpty(SelectedHost))
        {
            // No device row was clicked. Fall back to the address typed into
            // the diagnosis box, then to the first discovered device, so a
            // user who knows the IP can pair without waiting for discovery.
            var typed = (DiagnoseInput?.Text ?? "").Trim();
            if (System.Net.IPAddress.TryParse(typed, out _))
            {
                var foundPort = await NetDiagnostics.FindSyncPortAsync(typed);
                if (foundPort > 0)
                {
                    SelectedHost = typed;
                    SelectedPort = foundPort;
                    SelectedAppId = "";
                    SelectedDeviceId = "";
                }
            }

            if (string.IsNullOrEmpty(SelectedHost))
            {
                var first = MdnsBrowser.Shared.Devices.FirstOrDefault();
                if (first?.ResolvedHost is { Length: > 0 } discoveredHost && first.ResolvedPort > 0)
                {
                    SelectedHost = discoveredHost;
                    SelectedPort = first.ResolvedPort;
                    SelectedAppId = first.Endpoint.AppInfo.AppInstanceId;
                    SelectedDeviceId = first.Endpoint.EndpointInfo.DeviceId;
                }
            }
        }

        if (string.IsNullOrEmpty(SelectedHost))
        {
            SetPairStatus(L10n.SelectDeviceFirst, false);
            return;
        }
        if (SelectedPort <= 0)
        {
            SetPairStatus(L10n.PortNotReady, false);
            return;
        }

        PairButton?.SetValue(IsEnabledProperty, false);
        var pairedNow = false;
        try
        {
            var token = await PairingClient.Shared.TrustAsync(
                SelectedHost, SelectedPort, code, SelectedAppId, SelectedDeviceId);
            pairedNow = token != null;

            // Inline result, not a modal box. A rotated code is routine, so it
            // gets a plain sentence instead of "HTTP 403 {json}".
            SetPairStatus(pairedNow
                ? string.Format(L10n.PairingOk, SelectedHost)
                : PairingClient.Shared.LastFailure switch
                {
                    PairingClient.TrustFailure.CodeExpired => L10n.PairingCodeExpired,
                    PairingClient.TrustFailure.CodeRejected => L10n.PairingCodeRejected,
                    PairingClient.TrustFailure.Network => L10n.PairingUnreachable,
                    _ => L10n.SendFailed
                },
                pairedNow);
            if (pairedNow) PairingInput.Text = "";
        }
        finally
        {
            PairButton?.SetValue(IsEnabledProperty, true);
            // Force a rebuild: the device row's send button flips from
            // "pair then send" to "send clipboard" the moment a token exists.
            ReloadDevices(force: pairedNow);
        }
    }

    /// Writes the pairing result line, colouring it by outcome.
    private void SetPairStatus(string text, bool ok)
    {
        if (PairStatus == null) return;
        PairStatus.Text = text;
        PairStatus.Foreground = (Brush)Resources[ok ? "Success" : "Error"];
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

        var outcome = await SyncClient.PushPasteExAsync(latest, host, port);
        if (outcome.Ok)
        {
            MessageBox.Show(this, L10n.Sent, Brand.AppName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 403 is not a network problem: the peer is up but has not paired with
        // this device, so its server rejects the push. Telling the user "send
        // failed" is useless — point at the pairing box instead.
        if (outcome.NeedsPairing)
        {
            BeginPairingFor(host, port);
            MessageBox.Show(this, string.Format(L10n.PairRequiredFirst, host), Brand.AppName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        MessageBox.Show(this, outcome.Status > 0
                ? $"{L10n.SendFailed}（HTTP {outcome.Status}）"
                : L10n.SendFailed,
            Brand.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// Points the pairing box at a device so the user only has to type the code
    /// the other machine is showing.
    private void BeginPairingFor(string host, int port, string appId = "", string deviceId = "")
    {
        SelectedHost = host;
        SelectedPort = port;
        SelectedAppId = appId;
        SelectedDeviceId = deviceId;
        if (PairingInput != null)
        {
            PairingInput.Text = "";
            PairingInput.Focus();
        }
    }

    private void StartRefreshTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        var ticks = 0;
        timer.Tick += (_, _) =>
        {
            var code = PairingCode.Shared.Current;
            if (PairingCodeText != null && PairingCodeText.Text != code)
            {
                PairingCodeText.Text = code;
            }

            // Drops scanned peers that stopped answering. Raises DevicesChanged
            // only when something actually expired, so the list refreshes
            // through the same path as a fresh discovery.
            MdnsBrowser.Shared.ExpireScanned();

            ticks++;

            // The TCP sweep is the expensive fallback. Sweep every 30 s while
            // the device page is open (so the list feels live) and once every
            // five minutes otherwise: an idle app should not be poking 254
            // addresses a minute in the background.
            if (!SettingsStore.GetBool("subnetScan", true)) return;
            var devicesVisible = NavDevices.IsChecked == true
                && IsVisible
                && WindowState != WindowState.Minimized;
            var due = devicesVisible ? ticks % 6 == 0 : ticks == 2 || ticks % 60 == 0;
            if (due)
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

    private const int SwRestore = 9;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    /// Finds the main window of another MichaelClip process and puts it back
    /// on screen. Used when a second launch finds the show-window event
    /// missing: the running copy may still be starting up, and the user
    /// should not be left staring at a window that never appears.
    internal static void RestoreExistingInstance()
    {
        var self = System.Diagnostics.Process.GetCurrentProcess().Id;
        var found = IntPtr.Zero;

        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || (int)pid == self) return true;

            try
            {
                var name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
                if (!string.Equals(name, "MichaelClip", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }

            if (IsWindowVisible(hwnd))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (found == IntPtr.Zero) return;

        ShowWindow(found, SwRestore);
        SetForegroundWindow(found);
    }
}
