using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// Clipboard (pasteboard history) screen.
// Split out of Views.cs without changing any behaviour.
internal static partial class Views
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
}
