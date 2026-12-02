using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MichaelClip.Models;
using MichaelClip.Sync;

namespace MichaelClip.Views;

// MARK: - Global search window, mirrors macOS SearchWindowView.
// Triggered by a global shortcut (Alt+V etc.), shows paste history with
// keyboard navigation and one-shot paste.
public partial class SearchWindow : Window
{
    private readonly ObservableCollection<PasteCardVm> results = new();
    private int selectedIndex = -1;

    /// null means "all sources"; otherwise the raw source value to keep.
    /// Raw, not the display label, so "本机" (empty source) filters correctly.
    private string? sourceChoice;

    /// Display label -> raw source value for the source dropdown.
    private readonly Dictionary<string, string> sourceKeys = new();

    public SearchWindow()
    {
        InitializeComponent();
        ResultsList.ItemsSource = results;
        ResultsList.SelectionChanged += (_, _) =>
        {
            selectedIndex = ResultsList.SelectedIndex;
        };

        foreach (var label in new[]
                 {
                     L10n.FilterAllTime, L10n.FilterToday,
                     L10n.FilterLast7Days, L10n.FilterLast30Days
                 })
        {
            TimeFilter.Items.Add(label);
        }
        TimeFilter.SelectedIndex = 0;
        TimeFilter.SelectionChanged += (_, _) => Refresh();

        SourceFilter.SelectionChanged += (_, _) =>
        {
            sourceChoice = SourceFilter.SelectedIndex <= 0
                ? null
                : sourceKeys.TryGetValue(SourceFilter.SelectedItem as string ?? "", out var raw)
                    ? raw
                    : null;
            Refresh();
        };

        SearchBox.TextChanged += (_, _) =>
        {
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        };
        ClearBtn.Click += (_, _) =>
        {
            SearchBox.Text = "";
            SearchBox.Focus();
        };
    }

    public void ShowSearch()
    {
        SearchBox.Text = "";
        selectedIndex = -1;
        // Devices appear and disappear between openings, so rebuild the source
        // list from the current history instead of caching it once.
        ReloadSourceFilter();
        Refresh();

        Show();
        WindowState = WindowState.Normal;

        // Centre once the window exists: before Show() the DPI scale is
        // unknown and SystemParameters.WorkArea is in device pixels, which
        // pushed the popup off the right edge of a 150%-scaled display.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
            var wa = SystemParameters.WorkArea;
            var areaW = wa.Width / dpi.DpiScaleX;
            var areaH = wa.Height / dpi.DpiScaleY;
            Left = Math.Max(0, wa.Left / dpi.DpiScaleX + (areaW - ActualWidth) / 2);
            Top = Math.Max(0, wa.Top / dpi.DpiScaleY + (areaH - ActualHeight) / 2);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
        Activate();
        Topmost = true;
        SearchBox.Focus();
        SearchBox.SelectAll();
        Log.Info($"search window shown ({results.Count} items)");
    }

    public void HideSearch()
    {
        Hide();
    }

    private void Refresh()
    {
        // Reuse the view models by id: rebuilding 500 of them on every
        // keystroke threw away the cached display strings for the whole list.
        var keep = new HashSet<long>();
        for (var i = 0; i < results.Count; i++)
        {
            if (!Passes(results[i].Data)) continue;
            keep.Add(results[i].Id);
        }

        for (var i = results.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(results[i].Id)) results.RemoveAt(i);
        }

        var index = 0;
        foreach (var item in PasteStore.Shared.Items)
        {
            if (!Passes(item)) continue;
            var existing = IndexOf(item.Id);
            if (existing < 0)
            {
                results.Insert(index, new PasteCardVm(item));
            }
            else if (existing != index)
            {
                results.Move(existing, index);
            }
            index++;
        }

        CountLabel.Text = results.Count == 0
            ? L10n.SearchNoResult
            : string.Format(L10n.SearchCount, results.Count);

        ResultsList.SelectedIndex = selectedIndex >= 0 && selectedIndex < results.Count
            ? selectedIndex : 0;
    }

    /// Text query plus the two filters. The rules live in PasteFilter so they can
    /// be tested without a window; the "keep" pass and the rebuild pass must
    /// never disagree about what a match is.
    private bool Passes(PasteData data)
        => PasteFilter.Passes(data, SearchBox.Text?.Trim(), TimeFilter.SelectedIndex, sourceChoice);

    /// Rebuilds the source dropdown from the current history, keeping the
    /// previous selection when that device is still present.
    private void ReloadSourceFilter()
    {
        var previous = sourceChoice;
        var raws = PasteStore.Shared.Items
            .Select(i => i.Source ?? "")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        SourceFilter.Items.Clear();
        sourceKeys.Clear();
        SourceFilter.Items.Add(L10n.AllSources);
        foreach (var raw in raws)
        {
            var label = string.IsNullOrWhiteSpace(raw) ? L10n.LocalSource : raw;
            if (sourceKeys.ContainsKey(label)) continue;
            sourceKeys[label] = raw;
            SourceFilter.Items.Add(label);
        }

        // Restore the previous choice when that source is still in the history.
        var idx = 0;
        if (previous != null)
        {
            var label = sourceKeys.FirstOrDefault(kv => kv.Value == previous).Key;
            if (label != null) idx = SourceFilter.Items.IndexOf(label);
        }
        SourceFilter.SelectedIndex = idx < 0 ? 0 : idx;
    }

    private int IndexOf(long id)
    {
        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].Id == id) return i;
        }
        return -1;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            HideSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && ResultsList.SelectedItem is PasteCardVm vm)
        {
            // Same reasoning as the main list: an image row must land on the
            // clipboard as an image, not clear it with an empty string.
            Services.ClipboardService.Shared.WriteToClipboard(vm.Data.Item);
            HideSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            if (selectedIndex > 0) selectedIndex--;
            ResultsList.SelectedIndex = selectedIndex;
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            if (selectedIndex < results.Count - 1) selectedIndex++;
            ResultsList.SelectedIndex = selectedIndex;
            ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            e.Handled = true;
        }
    }
}
