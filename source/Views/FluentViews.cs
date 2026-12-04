using System.Windows.Forms.Integration;
using W = System.Windows;
using WC = System.Windows.Controls;
using M = System.Windows.Media;
using WI = System.Windows.Input;

namespace Shiyi;

internal static class FluentViews
{
    public static void Mount(Form form, WC.UserControl view)
    {
        form.HandleCreated += (_, _) => Native.ApplyWindowColors(form.Handle);
        if (form.IsHandleCreated) Native.ApplyWindowColors(form.Handle);
        form.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = view, BackColor = Theme.Background });
    }

    public static void Dialog(Form form, WC.UserControl view, string title, Size clientSize, Action? cancel = null)
    {
        form.Text = title; form.AutoScaleDimensions = new SizeF(96, 96); form.AutoScaleMode = AutoScaleMode.Dpi;
        form.ClientSize = clientSize; form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.MinimizeBox = form.MaximizeBox = false; form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        Mount(form, view);
        void Fit() { if (!form.IsDisposed) form.Bounds = WindowSizing.Fit(form.Size, form.Location, Screen.FromControl(form).WorkingArea, 8); }
        form.Shown += (_, _) => Fit();
        form.DpiChanged += (_, _) => { if (form.IsHandleCreated) form.BeginInvoke(Fit); };
        if (cancel != null) view.PreviewKeyDown += (_, e) => { if (e.Key == WI.Key.Escape && !e.Handled && !ComboOpen(e.OriginalSource)) { e.Handled = true; cancel(); } };
    }

    public static DialogResult ShowOwnedDialog(Form dialog, Form owner)
    {
        var area = Screen.FromControl(owner).WorkingArea;
        var bounds = owner.Bounds;
        var center = new Point(bounds.Left + (bounds.Width - dialog.Width) / 2, bounds.Top + (bounds.Height - dialog.Height) / 2);
        dialog.Bounds = WindowSizing.Fit(dialog.Size, center, area, 8);
        dialog.TopMost = owner.TopMost;
        return dialog.ShowDialog(owner);
    }

    // ElementHost can enter routed events without a synchronization context.
    public static Task RunOnUiAsync(WC.UserControl view, Func<Task> action) =>
        view.Dispatcher.InvokeAsync(action).Task.Unwrap();

    internal static bool ComboOpen(object source) => source is WC.ComboBox { IsDropDownOpen: true } || source is WC.ComboBoxItem;
    internal static M.Brush Brush(W.FrameworkElement view, string key) => (M.Brush)view.FindResource(key);
    internal static void SpeechButton(WC.Button button, WC.TextBlock icon, string label, bool active)
    {
        icon.Text = active ? "\uE71A" : "\uE767";
        string action = active ? "停止朗读" : label;
        button.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(button, action);
    }

    public static int OverflowPixels(WC.TextBox box, int dpi)
    {
        box.UpdateLayout();
        if (box.ViewportHeight <= 0) return 0;
        return (int)Math.Ceiling(Math.Max(0, box.ExtentHeight - box.ViewportHeight) * dpi / 96d);
    }
}

internal partial class WorkspaceView : WC.UserControl
{
    public WorkspaceView()
    {
        InitializeComponent();
        Direction.ItemsSource = TranslationDirections.All.Select(direction => direction.Label);
        VersionText.Text = $"v{typeof(WorkspaceView).Assembly.GetName().Version!.ToString(3)}  便携版";
    }

    public void SetCaptureMode(bool active, bool translate = false)
    {
        WC.Primitives.Selector.SetIsSelected(TranslateNav, !active);
        WC.Primitives.Selector.SetIsSelected(Capture, active && !translate);
        WC.Primitives.Selector.SetIsSelected(ScreenshotTranslate, active && translate);
    }

    public void ShortcutTag(WC.Button tag, string title, string shortcut, bool registered)
    {
        var content = new WC.WrapPanel { Orientation = WC.Orientation.Horizontal };
        content.Children.Add(new WC.TextBlock { Text = title, VerticalAlignment = W.VerticalAlignment.Center });
        content.Children.Add(new WC.Border
        {
            Style = (W.Style)FindResource("KeyChip"),
            Child = new WC.TextBlock { Text = shortcut.Replace(" ", ""), FontFamily = new M.FontFamily("Consolas"), FontSize = 10 }
        });
        if (!registered)
        {
            content.Children.Add(new WC.Border
            {
                Style = (W.Style)FindResource("ConflictChip"),
                Child = new WC.TextBlock { Text = "冲突", FontSize = 10, VerticalAlignment = W.VerticalAlignment.Center }
            });
        }
        tag.Content = content;
        string label = $"{title}快捷键 {shortcut}" + (registered ? "" : "，冲突");
        System.Windows.Automation.AutomationProperties.SetName(tag, label);
        tag.ToolTip = label + " · 点击修改";
    }
}
internal partial class PopupView : WC.UserControl { public PopupView() { InitializeComponent(); } }
internal partial class ApiView : WC.UserControl { public ApiView() { InitializeComponent(); } }
internal partial class PromptView : WC.UserControl { public PromptView() { InitializeComponent(); } }
internal partial class ShortcutView : WC.UserControl { public ShortcutView() { InitializeComponent(); } }
internal partial class HistoryView : WC.UserControl { public HistoryView() { InitializeComponent(); } }
