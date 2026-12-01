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

    public SearchWindow()
    {
        InitializeComponent();
        ResultsList.ItemsSource = results;
        ResultsList.SelectionChanged += (_, _) =>
        {
            selectedIndex = ResultsList.SelectedIndex;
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
        var q = SearchBox.Text?.Trim() ?? "";

        // Reuse the view models by id: rebuilding 500 of them on every
        // keystroke threw away the cached display strings for the whole list.
        var keep = new HashSet<long>();
        for (var i = 0; i < results.Count; i++)
        {
            if (!results[i].Data.Matches(q)) continue;
            keep.Add(results[i].Id);
        }

        for (var i = results.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(results[i].Id)) results.RemoveAt(i);
        }

        var index = 0;
        foreach (var item in PasteStore.Shared.Items)
        {
            if (!item.Matches(q)) continue;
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

        ResultsList.SelectedIndex = selectedIndex >= 0 && selectedIndex < results.Count
            ? selectedIndex : 0;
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
