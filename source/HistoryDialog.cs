namespace Shiyi;

internal sealed class HistoryDialog : Form
{
    internal readonly HistoryView View = new();
    readonly TranslationHistory history;
    public TranslationHistoryEntry? Selected { get; private set; }

    public HistoryDialog(TranslationHistory history)
    {
        this.history = history;
        FluentViews.Dialog(this, View, "翻译历史", new Size(570, 440), Close);
        View.Search.TextChanged += (_, _) => RefreshEntries();
        View.Entries.SelectionChanged += (_, _) => View.Restore.IsEnabled = View.Delete.IsEnabled = View.Entries.SelectedItem != null;
        View.Restore.Click += (_, _) => RestoreSelected();
        View.Entries.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is System.Windows.DependencyObject source
                && System.Windows.Controls.ItemsControl.ContainerFromElement(View.Entries, source) != null)
                RestoreSelected();
        };
        View.Entries.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            RestoreSelected();
        };
        View.Delete.Click += (_, _) =>
        {
            if (View.Entries.SelectedItem is TranslationHistoryEntry entry) Change(() => history.Delete(entry));
        };
        View.Clear.Click += (_, _) => Change(history.Clear);
        Shown += (_, _) => View.Search.Focus();
        RefreshEntries();
    }

    void RestoreSelected()
    {
        if (View.Entries.SelectedItem is not TranslationHistoryEntry entry) return;
        Selected = entry;
        DialogResult = DialogResult.OK;
        Close();
    }

    void RefreshEntries()
    {
        var entries = history.Search(View.Search.Text);
        View.Entries.ItemsSource = entries;
        View.Restore.IsEnabled = View.Delete.IsEnabled = false;
        View.Clear.IsEnabled = history.Search().Count > 0;
        View.Empty.Text = View.Search.Text.Trim().Length == 0 ? "还没有翻译记录" : "未找到匹配的翻译记录";
        View.Empty.Visibility = entries.Count == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        View.Status.Text = "";
    }

    void Change(Action change)
    {
        try { change(); RefreshEntries(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { View.Status.Text = "历史记录暂时无法保存，请稍后重试。"; }
    }
}
