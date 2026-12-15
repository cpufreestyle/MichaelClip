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
//
// The screen-building methods live in sibling partial files:
//   Views.Clipboard.cs  Views.Devices.cs  Views.Settings.cs
//   Views.Share.cs      Views.About.cs
// This file keeps only the helpers shared across screens.

internal static partial class Views
{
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
}
