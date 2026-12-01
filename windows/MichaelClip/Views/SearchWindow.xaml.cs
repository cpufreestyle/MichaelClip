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

        SearchBox.TextChanged += (_, _) => Refresh();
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
        Activate();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    public void HideSearch()
    {
        Hide();
    }

    private void Refresh()
    {
        var q = SearchBox.Text?.Trim() ?? "";
        results.Clear();
        foreach (var item in PasteStore.Shared.Items)
        {
            if (q.Length == 0 ||
                (item.Item.Text?.Contains(q, System.StringComparison.OrdinalIgnoreCase) ?? false) ||
                (item.Item.Url?.Contains(q, System.StringComparison.OrdinalIgnoreCase) ?? false))
            {
                results.Add(new PasteCardVm(item));
            }
        }
        ResultsList.SelectedIndex = selectedIndex >= 0 && selectedIndex < results.Count
            ? selectedIndex : 0;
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
            Clipboard.SetText(vm.Data.Item.Text ?? "");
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
