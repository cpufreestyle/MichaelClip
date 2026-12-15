using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// Settings screen and its shortcut-binding helpers.
// Split out of Views.cs without changing any behaviour.
internal static partial class Views
{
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
