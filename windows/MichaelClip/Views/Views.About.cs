using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// About screen: branding, info rows, and the in-place update-check row.
// Split out of Views.cs without changing any behaviour.
internal static partial class Views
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
}
