using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// Devices screen: pairing, discovery, and the reachability diagnostics panel.
// Split out of Views.cs without changing any behaviour.
internal static partial class Views
{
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
}
