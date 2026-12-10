using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// MARK: - Screen bodies
// Each screen is a plain StackPanel so the whole window stays code-behind:
// no extra XAML files to keep in sync with the shared business logic.

internal static class Views
{
    // About-page update row. Kept as a field so a background check can
    // refresh it in place without rebuilding the whole page.
    private static TextBlock? _updateStatus;
    private static Button? _updateAction;
    private static bool _updateChecking;

    /// Called after a check completes so the About page reflects the result.
    public static void RefreshUpdateRow()
    {
        var status = _updateStatus;
        var action = _updateAction;
        if (status is null || action is null) return;
        _updateChecking = false;

        var result = App.LastUpdateResult;
        if (result.Available)
        {
            status.Text = $"{L10n.UpdateAvailable} {result.Version}";
            action.Content = L10n.UpdateDownload;
            var url = result.DownloadUrl.Length > 0 ? result.DownloadUrl : result.ReleaseUrl;
            action.Tag = url;
            action.Visibility = Visibility.Visible;
        }
        else
        {
            status.Text = !App.UpdateCheckAttempted ? L10n.UpdateNotChecked
                : result.Checked ? L10n.UpdateUpToDate : L10n.UpdateCheckFailed;
            action.Content = L10n.CheckUpdates;
            action.Tag = null;
            action.Visibility = result.Checked ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public static UIElement ClipboardScreen(MainWindow host)
    {
        // Mirrors PasteboardContentView in SwiftUI: a VStack of header,
        // divider, type chips and the list. A Grid keeps the three bands
        // deterministic instead of relying on DockPanel fill behaviour.
        var root = new Grid { Margin = new Thickness(0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // divider
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // chips
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // list

        // ---- header: magnifier + search field + listening switch ----
        var header = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceLowest"],
            Padding = new Thickness(20, 0, 20, 0),
            Height = 64
        };
        var hg = new Grid();
        hg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hg.VerticalAlignment = VerticalAlignment.Stretch;

        var search = new TextBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 0, 12, 0),
            FontSize = 14
        };
        var hint = new TextBlock
        {
            Text = L10n.SearchPlaceholder,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0),
            FontSize = 14,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
            Visibility = Visibility.Visible
        };
        Panel.SetZIndex(hint, 10);
        // X clear button – mirrors SwiftUI xmark.circle.fill
        var clearBtn = new Button
        {
            Content = "\uE74D",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 12,
            Width = 28,
            Height = 28,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
            Cursor = Cursors.Hand,
            ToolTip = L10n.ClearSearch
        };
        clearBtn.Click += (_, _) =>
        {
            search.Text = "";
            search.Focus();
        };
        search.TextChanged += (_, _) =>
        {
            UpdateHint();
            clearBtn.Visibility = string.IsNullOrEmpty(search.Text)
                ? Visibility.Collapsed : Visibility.Visible;
            host.ApplyFilter(search.Text);
        };

        var searchHost = new Grid();
        searchHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(search, 0);
        Grid.SetColumn(clearBtn, 1);
        searchHost.Children.Add(search);
        searchHost.Children.Add(clearBtn);
        searchHost.Children.Add(hint);
        // The hint stays visible until the user types, like the macOS
        // placeholder. Hiding it on focus left an empty-looking bar because
        // this TextBox receives focus automatically when the window opens.
        void UpdateHint() => hint.Visibility = string.IsNullOrEmpty(search.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        search.LostFocus += (_, _) => UpdateHint();

        // Magnifier + field + clear button inside one rounded pill: the field
        // used to be transparent and borderless, so it read as stray text
        // floating in the header.
        var magnifier = new TextBlock
        {
            Text = "\uE721",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(11, 0, 0, 0),
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        var pillGrid = new Grid();
        pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(magnifier, 0);
        Grid.SetColumn(searchHost, 1);
        pillGrid.Children.Add(magnifier);
        pillGrid.Children.Add(searchHost);

        var searchPill = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceContainer"],
            BorderBrush = (Brush)Application.Current.Resources["OutlineVariant"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Height = 36,
            MaxWidth = 460,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0),
            Child = pillGrid
        };
        Grid.SetColumn(searchPill, 1);
        hg.Children.Add(searchPill);

        var listening = new CheckBox
        {
            Content = L10n.PasteboardListening,
            VerticalAlignment = VerticalAlignment.Center,
            IsChecked = Services.ClipboardService.Shared.IsEnabled,
            FontSize = 11,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
            ToolTip = L10n.PasteboardListening
        };
        listening.Checked += (_, _) => Services.ClipboardService.Shared.IsEnabled = true;
        listening.Unchecked += (_, _) => Services.ClipboardService.Shared.IsEnabled = false;
        Grid.SetColumn(listening, 2);
        hg.Children.Add(listening);
        header.Child = hg;
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var divider = new Border
        {
            Height = 1,
            Background = (Brush)Application.Current.Resources["OutlineVariant"]
        };
        Grid.SetRow(divider, 1);
        root.Children.Add(divider);

        // ---- type chips + trailing actions ----
        var chipRow = new Grid { Margin = new Thickness(20, 12, 20, 12) };
        chipRow.ColumnDefinitions.Add(new ColumnDefinition());
        chipRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var chips = new WrapPanel();
        var filters = new (string label, PasteType? type)[]
        {
            (L10n.AllTypes, null),
            (L10n.TypeText, PasteType.Text),
            (L10n.TypeUrl, PasteType.Url),
            (L10n.TypeHtml, PasteType.Html),
            (L10n.TypeImage, PasteType.Image),
            (L10n.TypeFile, PasteType.File),
            (L10n.TypeRtf, PasteType.Rtf),
            (L10n.TypeColor, PasteType.Color),
        };
        foreach (var (label, type) in filters)
        {
            var chip = new RadioButton
            {
                Content = label,
                GroupName = "TypeFilter",
                IsChecked = type == null,
                Margin = new Thickness(0, 0, 8, 8),
                Style = (Style)Application.Current.Resources["FilterChip"]
            };
            chip.Checked += (_, _) => host.SelectedType = type;
            chips.Children.Add(chip);
        }
        AddRight(chipRow, chips);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top
        };
        var sendFileBtn = new Button
        {
            Content = L10n.Current == Language.Chinese ? "投送文件…" : "Send File…",
            Margin = new Thickness(0, 0, 8, 0),
            Padding = new Thickness(10, 5, 10, 5)
        };
        sendFileBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
            if (dlg.ShowDialog(host) == true)
            {
                foreach (var f in dlg.FileNames) App.SendFileFromCommandLine(f);
                host.ReloadClipboard();
            }
        };
        actions.Children.Add(sendFileBtn);
        var clearButton = new Button
        {
            Content = L10n.ClearAll,
            Padding = new Thickness(10, 5, 10, 5)
        };
        clearButton.Click += (_, _) =>
        {
            PasteStore.Shared.Clear();
            host.ReloadClipboard();
        };
        actions.Children.Add(clearButton);
        Grid.SetColumn(actions, 1);
        AddRight(chipRow, actions);
        Grid.SetRow(chipRow, 2);
        root.Children.Add(chipRow);

        // ---- list ----
        var list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(20, 0, 20, 16),
            Padding = new Thickness(0, 0, 6, 0),
            ItemTemplate = (DataTemplate)Application.Current.Resources["PasteCard"],
            AllowDrop = true,
            // Cards must span the full row: the default Left alignment sized
            // each card to its text, which looked ragged.
            ItemContainerStyle = ListItemStyle()
        };
        // Without this the ItemsPresenter measures with infinite width and
        // TextTrimming never kicks in: long pastes produced a horizontal
        // scrollbar instead of an ellipsis.
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        ScrollViewer.SetCanContentScroll(list, true);
        list.Drop += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (var f in files) App.SendFileFromCommandLine(f);
                host.ReloadClipboard();
            }
        };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is PasteCardVm vm)
            {
                // Go through the service so images land on the clipboard as
                // images: the old SetText("") cleared the clipboard whenever
                // the selected row was not text.
                Services.ClipboardService.Shared.WriteToClipboard(vm.Data.Item);
                host.FlashCopy();
            }
        };
        host.ClipboardList = list;

        var emptyPanel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        emptyPanel.Children.Add(new TextBlock
        {
            Text = "\uE8FD",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 40,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["Outline"]
        });
        emptyPanel.Children.Add(new TextBlock
        {
            Text = L10n.NoPasteboardActivity,
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });
        emptyPanel.Children.Add(new TextBlock
        {
            Text = L10n.SearchPlaceholder,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = (Brush)Application.Current.Resources["Outline"]
        });
        host.ClipboardEmpty = emptyPanel;

        var listHost = new Grid();
        listHost.Children.Add(list);
        listHost.Children.Add(emptyPanel);
        Grid.SetRow(listHost, 3);
        root.Children.Add(listHost);
        return root;
    }

    public static UIElement DevicesScreen(MainWindow host)
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new StackPanel();

        // ---- header: device title + server status + refresh ----
        var header = new Grid { Margin = new Thickness(20, 16, 20, 0) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(new TextBlock
        {
            Text = L10n.DevicesTab,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.Resources["OnSurface"],
            VerticalAlignment = VerticalAlignment.Center
        });
        var statusDot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = (Brush)Application.Current.Resources["Success"],
            Margin = new Thickness(12, 0, 0, 0)
        };
        var statusText = new TextBlock
        {
            Text = $"{L10n.ServerListening} {SyncServer.Shared.Port}",
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        left.Children.Add(statusDot);
        left.Children.Add(statusText);

        var refreshBtn = new Button
        {
            Content = "\uE72C",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            Width = 36,
            Height = 36,
            ToolTip = L10n.SubnetScan
        };
        // A plain reload only re-reads the cached list. Sweep the subnet too,
        // so a peer that just came online shows up on the first click instead
        // of waiting for the minute timer.
        refreshBtn.Click += async (_, _) =>
        {
            refreshBtn.IsEnabled = false;
            try
            {
                await SubnetScanner.Shared.ScanAsync();
                host.ReloadDevices();
            }
            finally
            {
                refreshBtn.IsEnabled = true;
            }
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(refreshBtn, 1);
        header.Children.Add(left);
        header.Children.Add(refreshBtn);
        root.Children.Add(header);

        var divider = new Border { Height = 1, Background = (Brush)Application.Current.Resources["OutlineVariant"], Margin = new Thickness(20, 12, 20, 0) };
        root.Children.Add(divider);

        // ---- diagnosis: "why is the other machine not listed?" ----
        // Probing one address and printing what each port actually did turns
        // the four indistinguishable causes (offline / not running / firewall
        // drop / other service) into a fact the user can act on.
        var diagBar = new Grid { Margin = new Thickness(20, 12, 20, 0) };
        diagBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        diagBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var diagInput = new TextBox
        {
            Height = 36,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Consolas, Cascadia Mono"),
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = L10n.DiagnoseHint
        };
        var diagText = new TextBlock
        {
            Text = L10n.DiagnosePlaceholder,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            FontSize = 13,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        var diagInputHost = new Grid();
        diagInputHost.Children.Add(diagInput);
        diagInputHost.Children.Add(diagText);
        void SyncDiagHint() => diagText.Visibility = string.IsNullOrEmpty(diagInput.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        diagInput.TextChanged += (_, _) => SyncDiagHint();
        // Prefill the last known peer when there is one: that is almost always
        // the machine the user is missing.
        var lastPeer = KnownPeers.All.FirstOrDefault();
        if (lastPeer != null) diagInput.Text = lastPeer.Host;
        SyncDiagHint();

        var diagBtn = new Button
        {
            Content = L10n.Diagnose,
            Height = 36,
            Padding = new Thickness(14, 0, 14, 0)
        };
        Grid.SetColumn(diagInputHost, 0);
        Grid.SetColumn(diagBtn, 1);
        diagBar.Children.Add(diagInputHost);
        diagBar.Children.Add(diagBtn);

        var diagOut = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas, Cascadia Mono"),
            FontSize = 11,
            Margin = new Thickness(20, 8, 20, 0),
            MinHeight = 0,
            MaxHeight = 260,
            Visibility = Visibility.Collapsed,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = (Brush)Application.Current.Resources["SurfaceContainer"],
            BorderBrush = (Brush)Application.Current.Resources["OutlineVariant"],
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10)
        };
        host.DiagnoseInput = diagInput;
        host.DiagnoseOutput = diagOut;
        host.DiagnoseButton = diagBtn;
        diagBtn.Click += async (_, _) => await host.RunDiagnosticsAsync();

        root.Children.Add(diagBar);
        root.Children.Add(diagOut);

        // Local pairing code card
        var codeCard = Card();
        var codeGrid = new Grid();
        codeGrid.ColumnDefinitions.Add(new ColumnDefinition());
        codeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var codeLeft = new StackPanel();
        codeLeft.Children.Add(new TextBlock
        {
            Text = L10n.LocalPairingCode,
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11
        });
        var codeText = new TextBlock
        {
            Text = PairingCode.Shared.Current,
            FontSize = 28,
            FontWeight = FontWeights.Light,
            FontFamily = new FontFamily("Consolas, Cascadia Mono")
        };
        host.PairingCodeText = codeText;
        codeLeft.Children.Add(codeText);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var rotate = new Button { Content = L10n.RotateCode };
        rotate.Click += (_, _) =>
        {
            PairingCode.Shared.ForceRotate();
            codeText.Text = PairingCode.Shared.Current;
        };
        right.Children.Add(rotate);

        Grid.SetColumn(codeLeft, 0);
        Grid.SetColumn(right, 1);
        codeGrid.Children.Add(codeLeft);
        codeGrid.Children.Add(right);
        codeCard.Child = codeGrid;
        root.Children.Add(codeCard);

        // Pairing input row
        var pairCard = Card();
        var pairRow = new Grid();
        // Label · input · button. The old layout put the input in the
        // right-aligned column, which left the whole left half of the card
        // empty and made the field look like it belonged to nothing.
        pairRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pairRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pairRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // WPF TextBox.Tag does not render as placeholder text. Mirror the
        // macOS rounded TextField by overlaying a hint that hides on input,
        // so the field is clearly identifiable as a code entry box.
        var input = new TextBox
        {
            MaxLength = PairingCode.CodeLength,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Consolas, Cascadia Mono"),
            FontSize = 15
        };
        var inputHint = new TextBlock
        {
            Text = L10n.PairingCodeHint,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 10, 0),
            FontSize = 14,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        var inputHost = new Grid();
        inputHost.Children.Add(input);
        inputHost.Children.Add(inputHint);
        void RefreshInputHint() => inputHint.Visibility = string.IsNullOrEmpty(input.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        input.GotFocus += (_, _) => inputHint.Visibility = Visibility.Collapsed;
        input.LostFocus += (_, _) => RefreshInputHint();
        input.TextChanged += (_, _) => RefreshInputHint();
        host.PairingInput = input;

        var pairButton = new Button
        {
            Content = L10n.Pair,
            Style = (Style)Application.Current.Resources["AccentButton"],
            Margin = new Thickness(8, 0, 0, 0)
        };
        pairButton.Click += (_, _) => host.SubmitPairing();
        host.PairButton = pairButton;

        Grid.SetColumn(inputHost, 1);
        Grid.SetColumn(pairButton, 2);
        inputHost.VerticalAlignment = VerticalAlignment.Center;
        inputHost.HorizontalAlignment = HorizontalAlignment.Left;
        inputHost.MinWidth = 150;
        inputHost.Margin = new Thickness(0, 0, 8, 0);

        var pairLabel = new TextBlock
        {
            Text = L10n.PairWithDevice,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0)
        };
        Grid.SetColumn(pairLabel, 0);

        pairRow.Children.Add(pairLabel);
        pairRow.Children.Add(inputHost);
        pairRow.Children.Add(pairButton);

        // Result line instead of a modal box: pairing failures used to surface
        // as "HTTP 403 {"error":"Pairing code expired"}" in a system dialog,
        // which is both ugly and unreadable. The hint doubles as the resting
        // text so the row always explains what the code is.
        var pairStatus = new TextBlock
        {
            Text = L10n.PairingCodeHintLong,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        host.PairStatus = pairStatus;

        var pairStack = new StackPanel();
        pairStack.Children.Add(pairRow);
        pairStack.Children.Add(pairStatus);
        pairCard.Child = pairStack;
        root.Children.Add(pairCard);

        // Discovered devices
        var devicesPanel = new StackPanel();
        host.DevicesPanel = devicesPanel;
        root.Children.Add(devicesPanel);

        // Paired (remembered) devices
        var pairedPanel = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        host.PairedPanel = pairedPanel;
        root.Children.Add(pairedPanel);

        scroll.Content = root;
        return scroll;
    }

    public static UIElement SettingsScreen(MainWindow host)
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new StackPanel();

        // ---- Appearance ----
        root.Children.Add(Section(L10n.Appearance));

        var themeRow = SettingRow(L10n.Theme);
        var themeCombo = new ComboBox
        {
            SelectedIndex = (int)Theme.ThemeManager.Mode,
            MinWidth = 160,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        themeCombo.Items.Add(L10n.ThemeSystem);
        themeCombo.Items.Add(L10n.ThemeLight);
        themeCombo.Items.Add(L10n.ThemeDark);
        themeCombo.SelectionChanged += (_, _) =>
        {
            Theme.ThemeManager.Mode = (Theme.ThemeMode)themeCombo.SelectedIndex;
            host.ApplyTheme();
        };
        AddRight(themeRow, themeCombo);
        root.Children.Add(themeRow);

        var langRow = SettingRow(L10n.LanguageSetting);
        var langCombo = new ComboBox
        {
            SelectedIndex = L10n.Current == Language.English ? 0 : 1,
            MinWidth = 160,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        langCombo.Items.Add("English");
        langCombo.Items.Add("中文");
        langCombo.SelectionChanged += (_, _) =>
        {
            L10n.Current = langCombo.SelectedIndex == 0 ? Language.English : Language.Chinese;
            host.ReloadAll();
        };
        AddRight(langRow, langCombo);
        root.Children.Add(langRow);

        // Launch at startup: a Run-key entry the OS reads at sign-in. The
        // checkbox reflects the actual registry state (not a stored pref) so
        // it stays honest if the entry is added or removed out from under us.
        var startupRow = SettingRow(L10n.LaunchAtStartup, L10n.TipLaunchAtStartup);
        var startupToggle = new CheckBox
        {
            IsChecked = Services.StartupManager.IsEnabled(),
            VerticalAlignment = VerticalAlignment.Center
        };
        startupToggle.Checked += (_, _) => Services.StartupManager.Enable();
        startupToggle.Unchecked += (_, _) => Services.StartupManager.Disable();
        AddRight(startupRow, startupToggle);
        root.Children.Add(startupRow);

        var searchHeightRow = SettingRow(L10n.SearchWindowHeight);
        var searchHeight = SettingsStore.GetInt("searchWindowHeight", 332);
        var searchHeightSlider = new Slider
        {
            Minimum = 200,
            Maximum = 420,
            Value = searchHeight,
            IsSnapToTickEnabled = true,
            TickFrequency = 10,
            Width = 200,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var searchHeightText = new TextBlock
        {
            Text = searchHeight.ToString(),
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        searchHeightSlider.ValueChanged += (_, e) =>
        {
            var v = (int)e.NewValue;
            searchHeightText.Text = v.ToString();
            SettingsStore.Set("searchWindowHeight", v);
        };
        AddRight(searchHeightRow, searchHeightSlider);
        AddRight(searchHeightRow, searchHeightText);
        root.Children.Add(searchHeightRow);

        var urlPreviewRow = SettingRow(L10n.EnableUrlPreview, L10n.TipEnableUrlPreview);
        var urlPreviewToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("enableUrlPreview", false),
            VerticalAlignment = VerticalAlignment.Center
        };
        urlPreviewToggle.Checked += (_, _) => SettingsStore.Set("enableUrlPreview", true);
        urlPreviewToggle.Unchecked += (_, _) => SettingsStore.Set("enableUrlPreview", false);
        AddRight(urlPreviewRow, urlPreviewToggle);
        root.Children.Add(urlPreviewRow);

        // ---- Pasteboard ----
        root.Children.Add(Section(L10n.PasteboardSection));

        var pasteListenRow = SettingRow(L10n.PasteboardListening);
        var pasteListenToggle = new CheckBox
        {
            IsChecked = Services.ClipboardService.Shared.IsEnabled,
            VerticalAlignment = VerticalAlignment.Center
        };
        pasteListenToggle.Checked += (_, _) => Services.ClipboardService.Shared.IsEnabled = true;
        pasteListenToggle.Unchecked += (_, _) => Services.ClipboardService.Shared.IsEnabled = false;
        AddRight(pasteListenRow, pasteListenToggle);
        root.Children.Add(pasteListenRow);

        var pastePrimaryRow = SettingRow(L10n.PastePrimaryTypeOnly, L10n.TipPastePrimaryTypeOnly);
        var pastePrimaryToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("pastePrimaryTypeOnly", false),
            VerticalAlignment = VerticalAlignment.Center
        };
        pastePrimaryToggle.Checked += (_, _) => SettingsStore.Set("pastePrimaryTypeOnly", true);
        pastePrimaryToggle.Unchecked += (_, _) => SettingsStore.Set("pastePrimaryTypeOnly", false);
        AddRight(pastePrimaryRow, pastePrimaryToggle);
        root.Children.Add(pastePrimaryRow);

        var maxPasteRow = SettingRow(L10n.MaxNonFilePasteSize, L10n.TipMaxNonFilePasteSize);
        var maxPasteSlider = new Slider
        {
            Minimum = 1,
            Maximum = 64,
            Value = SettingsStore.GetInt("maxNonFilePasteSize", 16),
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            Width = 200,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var maxPasteText = new TextBlock
        {
            Text = $"{SettingsStore.GetInt("maxNonFilePasteSize", 16)} MB",
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        maxPasteSlider.ValueChanged += (_, e) =>
        {
            var v = (int)e.NewValue;
            maxPasteText.Text = $"{v} MB";
            SettingsStore.Set("maxNonFilePasteSize", v);
        };
        AddRight(maxPasteRow, maxPasteSlider);
        AddRight(maxPasteRow, maxPasteText);
        root.Children.Add(maxPasteRow);

        var soundRow = SettingRow(L10n.Sound);
        var soundToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("pasteSound", false),
            VerticalAlignment = VerticalAlignment.Center
        };
        soundToggle.Checked += (_, _) => SettingsStore.Set("pasteSound", true);
        soundToggle.Unchecked += (_, _) => SettingsStore.Set("pasteSound", false);
        AddRight(soundRow, soundToggle);
        root.Children.Add(soundRow);

        var syncTextRow = SettingRow(L10n.SyncText, L10n.TipSyncText);
        var syncTextToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("syncText", true),
            VerticalAlignment = VerticalAlignment.Center
        };
        syncTextToggle.Checked += (_, _) => SettingsStore.Set("syncText", true);
        syncTextToggle.Unchecked += (_, _) => SettingsStore.Set("syncText", false);
        AddRight(syncTextRow, syncTextToggle);
        root.Children.Add(syncTextRow);

        // ---- Storage ----
        root.Children.Add(Section(L10n.StorageSection));

        var storagePathRow = SettingRow(L10n.StoragePath);
        var storagePathText = new TextBlock
        {
            Text = SettingsStore.ResolveDirectory(),
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        AddRight(storagePathRow, storagePathText);
        root.Children.Add(storagePathRow);

        var maxStorageRow = SettingRow(L10n.MaxStorage, L10n.TipMaxStorage);
        var maxStorageSlider = new Slider
        {
            Minimum = 100,
            Maximum = 10000,
            Value = SettingsStore.GetInt("maxStorageMB", 2000),
            IsSnapToTickEnabled = true,
            TickFrequency = 100,
            Width = 200,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var maxStorageText = new TextBlock
        {
            Text = $"{SettingsStore.GetInt("maxStorageMB", 2000)} MB",
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        maxStorageSlider.ValueChanged += (_, e) =>
        {
            var v = (int)e.NewValue;
            maxStorageText.Text = $"{v} MB";
            SettingsStore.Set("maxStorageMB", v);
        };
        AddRight(maxStorageRow, maxStorageSlider);
        AddRight(maxStorageRow, maxStorageText);
        root.Children.Add(maxStorageRow);

        var expireRow = SettingRow(L10n.ExpireCleanup, L10n.TipExpireCleanup);
        var expireToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("expireCleanup", true),
            VerticalAlignment = VerticalAlignment.Center
        };
        expireToggle.Checked += (_, _) => SettingsStore.Set("expireCleanup", true);
        expireToggle.Unchecked += (_, _) => SettingsStore.Set("expireCleanup", false);
        AddRight(expireRow, expireToggle);
        root.Children.Add(expireRow);

        var cleanupPctRow = SettingRow(L10n.CleanupPercent, L10n.TipCleanupPercent);
        var cleanupPctSlider = new Slider
        {
            Minimum = 10,
            Maximum = 90,
            Value = SettingsStore.GetInt("cleanupPercent", 30),
            IsSnapToTickEnabled = true,
            TickFrequency = 10,
            Width = 200,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var cleanupPctText = new TextBlock
        {
            Text = $"{SettingsStore.GetInt("cleanupPercent", 30)}%",
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        cleanupPctSlider.ValueChanged += (_, e) =>
        {
            var v = (int)e.NewValue;
            cleanupPctText.Text = $"{v}%";
            SettingsStore.Set("cleanupPercent", v);
        };
        AddRight(cleanupPctRow, cleanupPctSlider);
        AddRight(cleanupPctRow, cleanupPctText);
        root.Children.Add(cleanupPctRow);

        // ---- Network ----
        root.Children.Add(Section(L10n.NetworkSection));

        var portRow = SettingRow(L10n.SyncPort, L10n.TipSyncPort);
        AddRight(portRow, new TextBlock
        {
            Text = SyncServer.Shared.Port.ToString(),
            Style = (Style)Application.Current.Resources["Muted"]
        });
        root.Children.Add(portRow);

        var discoveryRow = SettingRow(L10n.Discovery, L10n.TipDiscovery);
        var discoveryToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("discovery", true),
            VerticalAlignment = VerticalAlignment.Center
        };
        discoveryToggle.Checked += (_, _) =>
        {
            SettingsStore.Set("discovery", true);
            MdnsBrowser.Shared.Start();
            BroadcastDiscovery.Shared.Start();
        };
        discoveryToggle.Unchecked += (_, _) =>
        {
            SettingsStore.Set("discovery", false);
            MdnsBrowser.Shared.Stop();
            BroadcastDiscovery.Shared.Stop();
            host.ReloadDevices();
        };
        AddRight(discoveryRow, discoveryToggle);
        root.Children.Add(discoveryRow);

        var subnetRow = SettingRow(L10n.SubnetScan, L10n.TipSubnetScan);
        var subnetToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("subnetScan", true),
            VerticalAlignment = VerticalAlignment.Center
        };
        subnetToggle.Checked += (_, _) =>
        {
            SettingsStore.Set("subnetScan", true);
            _ = SubnetScanner.Shared.ScanAsync();
        };
        subnetToggle.Unchecked += (_, _) => SettingsStore.Set("subnetScan", false);
        AddRight(subnetRow, subnetToggle);
        root.Children.Add(subnetRow);

        var encryptRow = SettingRow(L10n.EncryptedSync, L10n.TipEncryptedSync);
        var encryptToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("encryptedSync", true),
            VerticalAlignment = VerticalAlignment.Center
        };
        encryptToggle.Checked += (_, _) => SettingsStore.Set("encryptedSync", true);
        encryptToggle.Unchecked += (_, _) => SettingsStore.Set("encryptedSync", false);
        AddRight(encryptRow, encryptToggle);
        root.Children.Add(encryptRow);

        var blacklistRow = SettingRow(L10n.Blacklist, L10n.TipBlacklist);
        var blacklistText = new TextBox
        {
            Text = SettingsStore.GetString("blacklist") ?? "",
            Width = 200,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        blacklistText.TextChanged += (_, _) => SettingsStore.Set("blacklist", blacklistText.Text);
        AddRight(blacklistRow, blacklistText);
        root.Children.Add(blacklistRow);

        var proxyRow = SettingRow(L10n.ManualProxy, L10n.TipManualProxy);
        var proxyToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("manualProxy", false),
            VerticalAlignment = VerticalAlignment.Center
        };
        proxyToggle.Checked += (_, _) => SettingsStore.Set("manualProxy", true);
        proxyToggle.Unchecked += (_, _) => SettingsStore.Set("manualProxy", false);
        AddRight(proxyRow, proxyToggle);
        root.Children.Add(proxyRow);

        var proxyHostRow = SettingRow(L10n.ProxyHost);
        var proxyHostText = new TextBox
        {
            Text = SettingsStore.GetString("proxyHost") ?? "",
            Width = 120,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        proxyHostText.TextChanged += (_, _) => SettingsStore.Set("proxyHost", proxyHostText.Text);
        AddRight(proxyHostRow, proxyHostText);
        root.Children.Add(proxyHostRow);

        var proxyPortRow = SettingRow(L10n.ProxyPort);
        var proxyPortText = new TextBox
        {
            Text = SettingsStore.GetInt("proxyPort", 1082).ToString(),
            Width = 80,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        proxyPortText.TextChanged += (_, _) =>
        {
            if (int.TryParse(proxyPortText.Text, out var p)) SettingsStore.Set("proxyPort", p);
        };
        AddRight(proxyPortRow, proxyPortText);
        root.Children.Add(proxyPortRow);

        // ---- Shortcut keys ----
        root.Children.Add(Section(L10n.ShortcutKeys));
        root.Children.Add(new TextBlock
        {
            Text = L10n.ShortcutKeysDesc,
            Style = (Style)Application.Current.Resources["Muted"],
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });

        // The listener may be unavailable (security software blocks keyboard
        // hooks). Say so rather than showing controls that do nothing.
        if (!Services.GlobalKeyboardListener.Shared.IsRunning)
        {
            root.Children.Add(new TextBlock
            {
                Text = L10n.ShortcutHookError,
                Style = (Style)Application.Current.Resources["Warning"],
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        // Inside a Card like every other section: a raw StackPanel here was
        // measured without a usable width, which collapsed the name column.
        var shortcutCard = Card();
        var shortcutRows = new StackPanel();
        host.ShortcutRowsPanel = shortcutRows;
        RebuildShortcutRows(host, shortcutRows);
        shortcutCard.Child = shortcutRows;
        root.Children.Add(shortcutCard);

        var resetAll = new Button
        {
            Content = L10n.ShortcutResetAll,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0)
        };
        resetAll.Click += (_, _) =>
        {
            Sync.ShortcutKeys.ResetAll();
            RebuildShortcutRows(host, shortcutRows);
        };
        root.Children.Add(resetAll);

        // ---- CLI tool ----
        root.Children.Add(Section(L10n.CliSection));
        var installCliRow = SettingRow(L10n.InstallCli);
        var installCliBtn = new Button
        {
            Content = L10n.InstallCli,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        installCliBtn.Click += (_, _) =>
        {
            try
            {
                var exePath = Environment.ProcessPath ?? "MichaelClip.exe";
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\App Paths\MichaelClip.exe");
                key?.SetValue("", exePath);
                using var pathKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment", true);
                var envPath = pathKey?.GetValue("Path") as string ?? "";
                if (!envPath.Split(';').Contains(System.IO.Path.GetDirectoryName(exePath)!, StringComparer.OrdinalIgnoreCase))
                {
                    pathKey?.SetValue("Path", envPath + ";" + System.IO.Path.GetDirectoryName(exePath));
                }
                MessageBox.Show(host, "CLI installed: `michaelclip` is now on PATH.", Brand.AppName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(host, ex.Message, Brand.AppName);
            }
        };
        AddRight(installCliRow, installCliBtn);
        root.Children.Add(installCliRow);

        var uninstallCliRow = SettingRow(L10n.UninstallCli);
        var uninstallCliBtn = new Button
        {
            Content = L10n.UninstallCli,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        uninstallCliBtn.Click += (_, _) =>
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\App Paths", true);
                key?.DeleteSubKeyTree("MichaelClip.exe", false);
                MessageBox.Show(host, "CLI uninstalled.", Brand.AppName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(host, ex.Message, Brand.AppName);
            }
        };
        AddRight(uninstallCliRow, uninstallCliBtn);
        root.Children.Add(uninstallCliRow);

        Cardify(root);
        scroll.Content = root;
        return scroll;
    }

    /// Regroups the flat settings list into one rounded card per section.
    /// Rows are built exactly as before; this pass only moves them into a
    /// container, so a new setting still just appends to the list.
    private static void Cardify(StackPanel root)
    {
        var children = root.Children.Cast<UIElement>().ToList();
        root.Children.Clear();

        StackPanel? card = null;
        void OpenCard()
        {
            var border = new Border
            {
                Background = (Brush)Application.Current.Resources["SurfaceContainer"],
                BorderBrush = (Brush)Application.Current.Resources["OutlineVariant"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 6, 16, 6),
                Margin = new Thickness(20, 0, 20, 14)
            };
            card = new StackPanel();
            border.Child = card;
            root.Children.Add(border);
        }

        foreach (var child in children)
        {
            if (child is TextBlock { Tag: "section" } caption)
            {
                caption.Margin = new Thickness(22, 14, 0, 8);
                caption.FontSize = 11;
                caption.FontWeight = FontWeights.SemiBold;
                root.Children.Add(caption);
                OpenCard();
                continue;
            }

            if (card == null) OpenCard();
            card!.Children.Add(child);
        }
    }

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

    // Mirrors AboutContentView in macos/MichaelClip/Views/DevicesViews.swift.
    public static UIElement AboutScreen()
    {
        var root = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(24, 0, 24, 40)
        };

        // Real app icon (embedded as a Resource) instead of a generic MDL2
        // glyph: the About page was the only screen with no branding at all.
        var icon = new Border
        {
            Width = 96,
            Height = 96,
            CornerRadius = new CornerRadius(22),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = (Brush)Application.Current.Resources["SurfaceContainer"]
        };
        try
        {
            // Painted as a brush rather than an Image child: a Border clips its
            // own background to CornerRadius, but not a child element, which
            // left the icon with square corners.
            var bitmap = new System.Windows.Media.Imaging.BitmapImage(
                new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute));
            icon.Background = new ImageBrush(bitmap) { Stretch = Stretch.Uniform };
        }
        catch
        {
            // Missing resource must not break the page.
            icon.Child = new TextBlock
            {
                Text = "\uE946",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 42,
                Foreground = (Brush)Application.Current.Resources["Primary"],
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        root.Children.Add(icon);

        root.Children.Add(new TextBlock
        {
            Text = Brand.AppName,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 18, 0, 0)
        });
        root.Children.Add(new TextBlock
        {
            Text = Brand.Tagline,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
            Margin = new Thickness(0, 6, 0, 0)
        });
        root.Children.Add(new TextBlock
        {
            Text = $"{L10n.Version} {Brand.Version} ({Brand.Revision})",
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"],
            Margin = new Thickness(0, 16, 0, 0)
        });

        // Two info rows in a card, so the page has structure instead of a
        // column of centred sentences.
        var card = new Border
        {
            Background = (Brush)Application.Current.Resources["SurfaceContainer"],
            BorderBrush = (Brush)Application.Current.Resources["OutlineVariant"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 4, 16, 4),
            Margin = new Thickness(0, 24, 0, 0),
            MaxWidth = 460
        };
        var rows = new StackPanel();
        rows.Children.Add(InfoRow("\uE774", "GitHub", Brand.Repository,
            "https://" + Brand.Repository));
        rows.Children.Add(InfoRow("\uE8F2", "版权", Brand.Copyright, null));
        rows.Children.Add(UpdateRow());
        card.Child = rows;
        root.Children.Add(card);

        return root;
    }

    /// Update row: a status label plus a button that either starts a check
    /// or opens the download page once a newer release is known.
    private static UIElement UpdateRow()
    {
        var grid = new Grid { MinHeight = 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new TextBlock
        {
            Text = "\uE895", // Segoe MDL2 "Sync"
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 14,
            Width = 22,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var status = new TextBlock
        {
            Text = L10n.UpdateNotChecked,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        Grid.SetColumn(status, 1);
        grid.Children.Add(status);

        var action = new Button
        {
            Content = L10n.CheckUpdates,
            FontSize = 11,
            Height = 28,
            Padding = new Thickness(10, 4, 10, 4),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)Application.Current.Resources["Primary"]
        };
        Grid.SetColumn(action, 2);
        grid.Children.Add(action);

        _updateStatus = status;
        _updateAction = action;
        // A check may have finished before the user opened this page.
        if (App.LastUpdateResult.Available) RefreshUpdateRow();

        action.Click += (_, _) =>
        {
            if (action.Tag is string url)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = url, UseShellExecute = true
                    });
                }
                catch { /* opening the browser is best effort */ }
                return;
            }
            if (_updateChecking) return;
            _updateChecking = true;
            status.Text = L10n.UpdateChecking;
            action.IsEnabled = false;
            _ = App.CheckForUpdatesAsync(showResult: true).ContinueWith(_ =>
                action.Dispatcher.InvokeAsync(() => action.IsEnabled = true));
        };

        return grid;
    }

    /// One About row: glyph, label, muted value, and an optional link target.
    private static UIElement InfoRow(string glyph, string label, string value, string? url)
    {
        var grid = new Grid { MinHeight = 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 22,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var text = new TextBlock
        {
            Text = $"{label}   {value}",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (url != null)
        {
            var open = new Button
            {
                Content = "\uE8A7",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 12,
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                ToolTip = url,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = (Brush)Application.Current.Resources["Primary"]
            };
            open.Click += (_, _) =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = url,
                        UseShellExecute = true
                    });
                }
                catch
                {
                    // Opening the browser is best effort.
                }
            };
            Grid.SetColumn(open, 2);
            grid.Children.Add(open);
        }

        return grid;
    }

    /// Row container for the pasteboard list: full-width, no chrome, and a
    /// soft PrimaryContainer highlight when selected (macOS card look).
    private static Style ListItemStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0)));

        var template = new ControlTemplate(typeof(ListBoxItem));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "Bd";
        border.SetBinding(Border.BackgroundProperty,
            new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.PaddingProperty, new Thickness(0));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        border.AppendChild(presenter);
        template.VisualTree = border;

        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty,
            Application.Current.Resources["PrimaryContainer"]));
        template.Triggers.Add(selected);

        var hover = new Trigger { Property = ListBoxItem.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty,
            Application.Current.Resources["SurfaceVariant"]));
        template.Triggers.Add(hover);

        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    private static Border Card() => new()
    {
        Background = (Brush)Application.Current.Resources["SurfaceContainer"],
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16),
        Margin = new Thickness(0, 0, 0, 10)
    };

    private static TextBlock Section(string title) => new()
    {
        Text = title,
        Tag = "section",
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 12, 0, 8),
        Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
    };

    /// A labelled settings row: text on the left, controls right-aligned.
    /// Call sites add widgets through AddRight() so they always land in the
    /// second column; a bare `row.Children.Add` would sit in column 0 and
    /// paint the widget over the label.
    private static Grid SettingRow(string label, string? tip = null)
    {
        // Uniform 44 px rows: without a MinHeight the row height followed
        // whichever control happened to be tallest, which made the list look
        // ragged (a 32 px combo next to a 28 px slider).
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 44 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["OnSurface"]
        };
        Grid.SetColumn(text, 0);
        grid.Children.Add(tip is null ? text : WithHelp(text, tip));
        return grid;
    }

    /// Wraps a label with a small help glyph and a hover explanation. Both
    /// columns are Auto and the host is left-aligned, so the glyph sits right
    /// after the label instead of drifting to the far end of the row.
    private static Grid WithHelp(UIElement label, string tip)
    {
        // One ToolTip instance on the host covers both the label and the
        // glyph. Giving the glyph its own ToolTip made WPF pick the wrong
        // one and the bubble never appeared.
        var tipControl = new ToolTip { Content = tip };
        var host = new Grid
        {
            ToolTip = tipControl,
            Cursor = Cursors.Help,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        // Show immediately on hover — WPF's ~400 ms default feels like the
        // tooltip never appears, which is exactly what the user reported.
        ToolTipService.SetInitialShowDelay(host, 0);
        ToolTipService.SetShowDuration(host, 12000);
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(label, 0);
        host.Children.Add(label);
        var glyph = new TextBlock
        {
            Text = "\uE897", // Segoe MDL2 "Help"
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        // Clicking the glyph opens the same tooltip as hovering.
        glyph.MouseLeftButtonUp += (_, _) =>
        {
            tipControl.PlacementTarget = host;
            tipControl.IsOpen = true;
        };
        Grid.SetColumn(glyph, 1);
        host.Children.Add(glyph);
        return host;
    }

    /// Adds a control to the right-hand column of a SettingRow, stacking
    /// several controls horizontally when a row has more than one.
    private static void AddRight(Grid row, UIElement control)
    {
        if (Grid.GetColumn(control) == 0)
        {
            Grid.SetColumn(control, 1);
        }
        var existing = row.Children.OfType<StackPanel>()
            .FirstOrDefault(p => Grid.GetColumn(p) == 1 && p.Tag as string == "setting-content");
        if (existing == null)
        {
            existing = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = "setting-content"
            };
            Grid.SetColumn(existing, 1);
            row.Children.Add(existing);
        }
        existing.Children.Add(control);
    }
    /// Rebuilds the shortcut list. Called after every change so the displayed
    /// bindings always match the store.
    private static void RebuildShortcutRows(MainWindow host, StackPanel panel)
    {
        panel.Children.Clear();

        foreach (var action in Sync.ShortcutKeys.All)
        {
            var keys = Sync.ShortcutKeys.Current.TryGetValue(action, out var k) ? k : new List<KeyboardKey>();
            var display = Sync.ShortcutKeys.Display(keys);

            var row = new Grid { MinHeight = 44, Margin = new Thickness(0, 2, 0, 2) };
            // Three explicit columns instead of SettingRow + AddRight: the
            // binding text must sit in its own column, or it renders flush
            // against the action name ("隐藏窗口Esc") with no separation.
            // MinWidth so the name can never be squeezed to ".." when the row
            // is measured against a small width.
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = Sync.ShortcutKeys.Label(action),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 12, 0),
                Foreground = (Brush)Application.Current.Resources["OnSurface"]
            };
            Grid.SetColumn(name, 0);
            // Shortcut names are CrossPaste jargon ("paste primary type"):
            // the same help glyph + hover text as the settings rows makes
            // each action self-explanatory without opening a manual.
            row.Children.Add(WithHelp(name, Sync.ShortcutKeys.Hint(action)));

            var panelRight = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            var label = new TextBlock
            {
                Text = string.IsNullOrEmpty(display) ? L10n.ShortcutNotSet : display,
                Style = (Style)Application.Current.Resources["Muted"],
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextAlignment = TextAlignment.Right,
                Width = 88,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            Grid.SetColumn(buttons, 2);
            row.Children.Add(buttons);

            var record = new Button
            {
                Content = L10n.ShortcutChange,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(4, 0, 0, 0)
            };
            record.Click += (_, _) => CaptureShortcut(host, action, label, record);
            buttons.Children.Add(record);

            var clear = new Button
            {
                Content = L10n.ShortcutClear,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(4, 0, 0, 0)
            };
            clear.Click += (_, _) =>
            {
                Sync.ShortcutKeys.Set(action, new List<KeyboardKey>());
                RebuildShortcutRows(host, panel);
            };
            buttons.Children.Add(clear);

            var reset = new Button
            {
                Content = L10n.ShortcutResetDefault,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(4, 0, 0, 0)
            };
            reset.Click += (_, _) =>
            {
                Sync.ShortcutKeys.Reset(action);
                RebuildShortcutRows(host, panel);
            };
            buttons.Children.Add(reset);

            panel.Children.Add(row);
        }
    }

    /// Enters edit mode and waits for the user to press the new binding. The
    /// listener reports the keys it sees; when the combination is valid it is
    /// stored and edit mode ends.
    private static void CaptureShortcut(MainWindow host, string action, TextBlock label, Button button)
    {
        var listener = Services.GlobalKeyboardListener.Shared;
        if (!listener.IsRunning)
        {
            MessageBox.Show(Application.Current.MainWindow!, L10n.ShortcutHookError,
                Brand.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var pressed = new List<KeyboardKey>();
        button.Content = L10n.ShortcutRecording;

        void OnKey(KeyboardKey key)
        {
            if (!pressed.Contains(key))
            {
                pressed.Add(key);
            }
            label.Text = Sync.ShortcutKeys.Display(pressed);
        }

        void Finish(bool save)
        {
            listener.KeyPressed -= OnKey;
            listener.KeyPressed -= OnCommit;
            listener.EditMode = false;
            button.Content = L10n.ShortcutRecording;

            // A binding needs at least one modifier, otherwise a single key
            // press would fire it while the user types anywhere.
            if (save && pressed.Count > 0
                && pressed.Any(KeyboardKeys.IsModifier))
            {
                Sync.ShortcutKeys.Set(action, pressed);
            }
            else if (save && pressed.Count > 0)
            {
                MessageBox.Show(Application.Current.MainWindow!, L10n.ShortcutModifierRequired,
                    Brand.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
            }

            host.ReloadAll();
        }

        void OnCommit(KeyboardKey key) => Finish(save: key.Name != "Esc");

        listener.KeyPressed += OnKey;
        listener.KeyPressed += OnCommit;
        listener.EditMode = true;
        label.Text = L10n.ShortcutRecording;
}
}
