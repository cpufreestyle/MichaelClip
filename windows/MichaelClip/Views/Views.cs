using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// MARK: - Screen bodies
// Each screen is a plain StackPanel so the whole window stays code-behind:
// no extra XAML files to keep in sync with the shared business logic.

internal static class Views
{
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

        hg.Children.Add(new TextBlock
        {
            Text = "\uE721",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });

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
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        };
        var searchHost = new Grid();
        searchHost.Children.Add(search);
        searchHost.Children.Add(hint);
        void UpdateHint() => hint.Visibility = string.IsNullOrEmpty(search.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        search.GotFocus += (_, _) => hint.Visibility = Visibility.Collapsed;
        search.LostFocus += (_, _) => UpdateHint();
        search.TextChanged += (_, _) => { UpdateHint(); host.ApplyFilter(search.Text); };
        Grid.SetColumn(searchHost, 1);
        hg.Children.Add(searchHost);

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
        chipRow.Children.Add(chips);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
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
        chipRow.Children.Add(actions);
        Grid.SetRow(chipRow, 2);
        root.Children.Add(chipRow);

        // ---- list ----
        var list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(20, 0, 20, 20),
            ItemTemplate = (DataTemplate)Application.Current.Resources["PasteCard"],
            AllowDrop = true
        };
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
            if (list.SelectedItem is PasteData data)
            {
                Clipboard.SetText(data.Item.Text ?? "");
                host.FlashCopy();
            }
        };
        host.ClipboardList = list;

        var emptyPanel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        emptyPanel.Children.Add(new TextBlock
        {
            Text = "\uE8FD",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 32,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });
        emptyPanel.Children.Add(new TextBlock
        {
            Text = L10n.NoPasteboardActivity,
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0),
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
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

        // Local pairing code card
        var codeCard = Card();
        var codeGrid = new Grid();
        codeGrid.ColumnDefinitions.Add(new ColumnDefinition());
        codeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(new TextBlock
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
        left.Children.Add(codeText);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var rotate = new Button { Content = L10n.RotateCode };
        rotate.Click += (_, _) =>
        {
            PairingCode.Shared.ForceRotate();
            codeText.Text = PairingCode.Shared.Current;
        };
        right.Children.Add(rotate);

        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        codeGrid.Children.Add(left);
        codeGrid.Children.Add(right);
        codeCard.Child = codeGrid;
        root.Children.Add(codeCard);

        // Pairing input row
        var pairCard = Card();
        var pairRow = new Grid();
        pairRow.ColumnDefinitions.Add(new ColumnDefinition());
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

        Grid.SetColumn(inputHost, 0);
        Grid.SetColumn(pairButton, 1);
        pairRow.Children.Add(inputHost);
        pairRow.Children.Add(pairButton);
        pairCard.Child = pairRow;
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

        // Appearance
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
        themeRow.Children.Add(themeCombo);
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
        langRow.Children.Add(langCombo);
        root.Children.Add(langRow);

        // Sync
        root.Children.Add(Section(L10n.Sync));

        var relayRow = SettingRow(L10n.EnableRelay);
        var relayToggle = new CheckBox
        {
            IsChecked = SettingsStore.GetBool("enableRelay", true),
            VerticalAlignment = VerticalAlignment.Center
        };
        relayToggle.Checked += (_, _) => SettingsStore.Set("enableRelay", true);
        relayToggle.Unchecked += (_, _) => SettingsStore.Set("enableRelay", false);
        relayRow.Children.Add(relayToggle);
        root.Children.Add(relayRow);

        var ctxMenuRow = SettingRow(L10n.Current == Language.Chinese ? "系统右键菜单「通过 MichaelClip 发送」" : "Explorer Context Menu (Send via MichaelClip)");
        var ctxMenuBtn = new Button
        {
            Content = L10n.Current == Language.Chinese ? "注册右键菜单" : "Register Menu",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        ctxMenuBtn.Click += (_, _) =>
        {
            try
            {
                var exePath = Environment.ProcessPath ?? "MichaelClip.exe";
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\*\shell\MichaelClip");
                key?.SetValue("", L10n.Current == Language.Chinese ? "通过 MichaelClip 隔空投送" : "Send via MichaelClip");
                using var cmd = key?.CreateSubKey("command");
                cmd?.SetValue("", $"\"{exePath}\" --send \"%1\"");
                MessageBox.Show(host, L10n.Current == Language.Chinese ? "右键菜单注册成功！" : "Context menu registered!", Brand.AppName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(host, ex.Message, Brand.AppName);
            }
        };
        ctxMenuRow.Children.Add(ctxMenuBtn);
        root.Children.Add(ctxMenuRow);

        var captureRow = SettingRow(L10n.EnableCapture);
        var captureToggle = new CheckBox
        {
            IsChecked = Services.ClipboardService.Shared.IsEnabled,
            VerticalAlignment = VerticalAlignment.Center
        };
        captureToggle.Checked += (_, _) => Services.ClipboardService.Shared.IsEnabled = true;
        captureToggle.Unchecked += (_, _) => Services.ClipboardService.Shared.IsEnabled = false;
        captureRow.Children.Add(captureToggle);
        root.Children.Add(captureRow);

        var portRow = SettingRow(L10n.SyncPort);
        portRow.Children.Add(new TextBlock
        {
            Text = SyncServer.Shared.Port.ToString(),
            Style = (Style)Application.Current.Resources["Muted"]
        });
        root.Children.Add(portRow);

        // Shortcut keys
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

        var shortcutRows = new StackPanel();
        host.ShortcutRowsPanel = shortcutRows;
        RebuildShortcutRows(host, shortcutRows);
        root.Children.Add(shortcutRows);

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

        scroll.Content = root;
        return scroll;
    }

    // Mirrors ShareContentView in macos/MichaelClip/Views/DevicesViews.swift.
    public static UIElement ShareScreen()
    {
        var root = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        root.Children.Add(new TextBlock
        {
            Text = "\uE72D",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 40,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
        });
        root.Children.Add(new TextBlock
        {
            Text = L10n.ShareTab,
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 18, 0, 12)
        });
        var link = new TextBlock
        {
            Text = Brand.Homepage,
            FontSize = 14,
            Foreground = (Brush)Application.Current.Resources["Primary"],
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Hand,
            TextDecorations = TextDecorations.Underline
        };
        link.MouseLeftButtonUp += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Brand.Homepage) { UseShellExecute = true }); }
            catch { /* no browser available */ }
        };
        root.Children.Add(link);
        return root;
    }

    // Mirrors AboutContentView in macos/MichaelClip/Views/DevicesViews.swift.
    public static UIElement AboutScreen()
    {
        var root = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        root.Children.Add(new TextBlock
        {
            Text = "\uE946",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 56,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["Primary"]
        });
        root.Children.Add(new TextBlock
        {
            Text = Brand.AppName,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 14, 0, 0)
        });
        root.Children.Add(new TextBlock
        {
            Text = $"{L10n.Version}: {Brand.Version} ({Brand.Revision})",
            Style = (Style)Application.Current.Resources["Muted"],
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0)
        });
        root.Children.Add(new TextBlock
        {
            Text = Brand.Copyright,
            Style = (Style)Application.Current.Resources["Muted"],
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        });
        root.Children.Add(new TextBlock
        {
            Text = Brand.Tagline,
            Style = (Style)Application.Current.Resources["Muted"],
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(24, 28, 24, 0)
        });
        return root;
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
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 12, 0, 8),
        Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
    };

    private static Grid SettingRow(string label)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);
        return grid;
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

            var row = SettingRow(Sync.ShortcutKeys.Label(action));
            var panelRight = new StackPanel { Orientation = Orientation.Horizontal };

            var label = new TextBlock
            {
                Text = string.IsNullOrEmpty(display) ? L10n.ShortcutNotSet : display,
                Style = (Style)Application.Current.Resources["Muted"],
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 90
            };
            panelRight.Children.Add(label);

            var record = new Button { Content = L10n.ShortcutRecording, Margin = new Thickness(6, 0, 0, 0) };
            record.Click += (_, _) => CaptureShortcut(host, action, label, record);
            panelRight.Children.Add(record);

            var clear = new Button { Content = L10n.ShortcutClear, Margin = new Thickness(6, 0, 0, 0) };
            clear.Click += (_, _) =>
            {
                Sync.ShortcutKeys.Set(action, new List<KeyboardKey>());
                RebuildShortcutRows(host, panel);
            };
            panelRight.Children.Add(clear);

            var reset = new Button { Content = L10n.ShortcutResetDefault, Margin = new Thickness(6, 0, 0, 0) };
            reset.Click += (_, _) =>
            {
                Sync.ShortcutKeys.Reset(action);
                RebuildShortcutRows(host, panel);
            };
            panelRight.Children.Add(reset);

            row.Children.Add(panelRight);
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
