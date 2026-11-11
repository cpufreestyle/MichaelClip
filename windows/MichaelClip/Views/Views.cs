using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
        var root = new DockPanel { Margin = new Thickness(0) };

        // Search row
        var searchRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        searchRow.Children.Add(new TextBox
        {
            MinWidth = 260,
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = L10n.SearchPlaceholder
        });
        var search = (TextBox)searchRow.Children[^1];
        search.TextChanged += (_, _) => host.ApplyFilter(search.Text);

        var clearButton = new Button { Content = L10n.ClearAll, Margin = new Thickness(8, 0, 0, 0) };
        clearButton.Click += (_, _) =>
        {
            PasteStore.Shared.Clear();
            host.ReloadClipboard();
        };
        searchRow.Children.Add(clearButton);

        var sendFileBtn = new Button
        {
            Content = L10n.Current == Language.Chinese ? "投送文件…" : "Send File…",
            Margin = new Thickness(8, 0, 0, 0)
        };
        sendFileBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true };
            if (dlg.ShowDialog(host) == true)
            {
                foreach (var f in dlg.FileNames)
                {
                    App.SendFileFromCommandLine(f);
                }
                host.ReloadClipboard();
            }
        };
        searchRow.Children.Add(sendFileBtn);

        root.AllowDrop = true;
        root.Drop += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (var f in files)
                {
                    App.SendFileFromCommandLine(f);
                }
                host.ReloadClipboard();
            }
        };

        DockPanel.SetDock(searchRow, Dock.Top);
        root.Children.Add(searchRow);

        // Type filter chips
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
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
                Margin = new Thickness(0, 0, 6, 6),
                Style = (Style)Application.Current.Resources["NavButton"]
            };
            chip.Checked += (_, _) => host.SelectedType = type;
            chips.Children.Add(chip);
        }

        var chipsHost = new DockPanel();
        DockPanel.SetDock(chipsHost, Dock.Top);
        chipsHost.Children.Add(chips);
        root.Children.Add(chipsHost);

        // A one-line reminder of the shortcuts that do something right now.
        var hints = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var action in new[]
                 {
                     Sync.ShortcutKeys.ShowMain,
                     Sync.ShortcutKeys.ShowSearch,
                     Sync.ShortcutKeys.Paste,
                 })
        {
            var display = Sync.ShortcutKeys.Display(action);
            if (string.IsNullOrEmpty(display)) continue;
            hints.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["SurfaceContainerHigh"],
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = $"{Sync.ShortcutKeys.Label(action)}: {display}",
                    FontSize = 11,
                    Foreground = (Brush)Application.Current.Resources["OnSurfaceVariant"]
                }
            });
        }
        var hintHost = new DockPanel();
        DockPanel.SetDock(hintHost, Dock.Top);
        hintHost.Children.Add(hints);
        root.Children.Add(hintHost);

        // List
        var list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            ItemTemplate = (DataTemplate)Application.Current.Resources["PasteCard"]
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

        var empty = new TextBlock
        {
            Text = L10n.EmptyClipboard,
            Style = (Style)Application.Current.Resources["Muted"],
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        host.ClipboardEmpty = empty;

        var grid = new Grid();
        grid.Children.Add(list);
        grid.Children.Add(empty);
        root.Children.Add(grid);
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

        var input = new TextBox
        {
            MaxLength = PairingCode.CodeLength,
            Tag = L10n.PairingCodeHint
        };
        host.PairingInput = input;

        var pairButton = new Button
        {
            Content = L10n.Pair,
            Style = (Style)Application.Current.Resources["AccentButton"],
            Margin = new Thickness(8, 0, 0, 0)
        };
        pairButton.Click += (_, _) => host.SubmitPairing();
        host.PairButton = pairButton;

        Grid.SetColumn(input, 0);
        Grid.SetColumn(pairButton, 1);
        pairRow.Children.Add(input);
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

    public static UIElement AboutScreen()
    {
        var root = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        root.Children.Add(new TextBlock
        {
            Text = Brand.AppName,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold
        });
        root.Children.Add(new TextBlock
        {
            Text = Brand.Tagline,
            Style = (Style)Application.Current.Resources["Muted"],
            Margin = new Thickness(0, 4, 0, 16)
        });
        root.Children.Add(new TextBlock
        {
            Text = $"{L10n.Version}: {Brand.Version} ({Brand.Revision})",
            Margin = new Thickness(0, 0, 0, 4)
        });
        root.Children.Add(new TextBlock
        {
            Text = Brand.Copyright,
            Style = (Style)Application.Current.Resources["Muted"]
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
