namespace Shiyi;

internal sealed class TranslationPopup : Form
{
    internal readonly PopupView View = new();
    Point anchor;
    bool pinned, loading;
    readonly System.Windows.Threading.DispatcherTimer fitTimer;
    public event Action? OpenMain;
    public event Action? PinnedChanged;
    public bool Pinned
    {
        get => pinned;
        set
        {
            if (pinned == value) return;
            pinned = value; TopMost = true;
            View.PinLabel.Text = value ? "已置顶" : "置顶";
            View.Pin.IsChecked = value;
            PinnedChanged?.Invoke();
        }
    }
    protected override bool ShowWithoutActivation => true;
    public TranslationPopup()
    {
        SuspendLayout();
        Text = "拾译 · 快捷译文"; Font = Theme.Font(); BackColor = Theme.Background;
        AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96); ClientSize = new Size(440, 238);
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual;
        FluentViews.Mount(this, View);
        fitTimer = new() { Interval = TimeSpan.FromMilliseconds(130) };
        fitTimer.Tick += (_, _) => { fitTimer.Stop(); if (Visible) ResizeForText(); };
        VisibleChanged += (_, _) => { if (!Visible) { fitTimer.Stop(); SetLoading(false); } };
        View.Pin.Click += (_, _) => Pinned = !Pinned;
        View.ClosePopup.Click += (_, _) => Hide();
        View.Open.Click += (_, _) => { Hide(); OpenMain?.Invoke(); };
        View.Copy.Click += (_, _) => _ = FluentViews.RunOnUiAsync(View, async () =>
        {
            try { await ClipboardService.RetryAsync(() => Clipboard.SetText(View.Result.Text)); View.Copy.Content = "已复制"; }
            catch { View.Copy.Content = "请重试"; }
        });
        View.Header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.Handled) return;
            Native.ReleaseCapture(); Native.SendMessage(Handle, 0x00a1, new IntPtr(2), IntPtr.Zero); anchor = Location;
        };
        WindowChrome.ApplyPopup(this, 11);
        DpiChanged += (_, _) => { if (Visible) BeginInvoke(ResizeForText); };
        ResumeLayout(true);
    }
    public void Loading(string text, Point point)
    {
        if (!Pinned || !Visible) anchor = new Point(point.X + Px(16), point.Y + Px(20));
        View.Source.Text = text.Replace("\r", " ").Replace("\n", " ");
        View.Result.Clear();
        View.Result.Foreground = FluentViews.Brush(View, "InkBrush");
        View.Copy.Content = "复制译文";
        View.Copy.IsEnabled = View.Speak.IsEnabled = false;
        View.Status.Text = "";
        SetLoading(true);
        var area = Pinned && Visible ? Screen.FromControl(this).WorkingArea : Screen.FromPoint(point).WorkingArea;
        Bounds = WindowSizing.Fit(new Size(Px(440), Px(238)), anchor, area, Px(12));
        anchor = Location;
        if (!Visible) Show();
    }
    public void AppendTranslation(string piece)
    {
        if (!Visible || !loading) return;
        View.Result.AppendText(piece);
        if (!fitTimer.IsEnabled) fitTimer.Start();
    }

    public void Complete(string text, bool error = false)
    {
        fitTimer.Stop();
        SetLoading(false);
        View.Result.Text = text;
        View.Result.Foreground = FluentViews.Brush(View, error ? "WarnBrush" : "InkBrush");
        View.Copy.IsEnabled = View.Speak.IsEnabled = !error && text.Length > 0;
        if (Visible) ResizeForText();
    }

    public void CancelTranslation()
    {
        if (!loading) return;
        if (Pinned && Visible) Complete("已取消翻译。", true);
        else Hide();
    }

    void SetLoading(bool value)
    {
        loading = value;
        View.ResultProgress.Visibility = value ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    int Px(int value) => (int)Math.Round(value * DeviceDpi / 96d);
    void ResizeForText()
    {
        if (IsDisposed) return;
        View.UpdateLayout();
        double textHeight = View.Result.ExtentHeight;
        int chrome = Height - (int)Math.Round(View.Result.ViewportHeight * DeviceDpi / 96d);
        int height = Math.Max(Px(238), chrome + (int)Math.Ceiling(textHeight * DeviceDpi / 96d));
        var area = Screen.FromPoint(anchor).WorkingArea;
        Bounds = WindowSizing.Fit(new Size(Width, height), anchor, area, Px(12));
    }
    public void DismissForOutsideClick(Point point)
    { if (Visible && !Pinned && !Bounds.Contains(point)) Hide(); }
}
