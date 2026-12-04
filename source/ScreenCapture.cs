using System.Drawing.Drawing2D;

namespace Shiyi;

internal enum CaptureAction { CopyImage, Translate, CopyText, Pin, Save }

internal sealed class ScreenCapture : Form
{
    readonly Bitmap desktop;
    readonly Rectangle virtualBounds;
    readonly CaptureToolbar toolbar = new() { Visible = false, AccessibleName = "截图标注工具栏" };
    readonly Dictionary<CaptureTool, Button> toolButtons = new();
    readonly List<CaptureColorButton> colors = new();
    readonly List<CaptureMark> marks = new();
    readonly ToolTip tips = new();
    readonly Button undo;
    readonly CapturePreview preview;
    readonly CaptureWindows windows;
    readonly Size dragThreshold;
    readonly CaptureAction initialAction;
    readonly CaptureCursor crosshair;
    readonly System.Windows.Forms.Timer frameTimer = new() { Interval = 16 };
    Point origin, current;
    Rectangle selected, displayedSelection, hintBounds, pendingInk, pressedSuggestion;
    bool framePending;
    bool pointerDown, dragging, selectionReady;
    CaptureTool tool;
    CaptureMark? activeMark;
    TextBox? textEditor;
    Color ink = Color.FromArgb(255, 69, 58);
    public Bitmap? Result { get; private set; }
    public CaptureAction Action { get; private set; }
    public string? SavedPath { get; private set; }
    public Point ScreenLocation => new(virtualBounds.X + selected.X, virtualBounds.Y + selected.Y);

    public ScreenCapture(Bitmap desktop, Rectangle bounds, IntPtr includedWindow = default, IntPtr includedMainWindow = default, CaptureAction action = CaptureAction.CopyImage)
    {
        this.desktop = desktop; virtualBounds = bounds; initialAction = Action = action;
        AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual; Bounds = bounds;
        TopMost = true; ShowInTaskbar = false; DoubleBuffered = true; KeyPreview = true;
        crosshair = new CaptureCursor(DeviceDpi); Cursor = crosshair.Value;
        Text = action switch
        {
            CaptureAction.Translate => "拾译 · 截图翻译",
            CaptureAction.CopyText => "拾译 · 截图取字",
            _ => "拾译 · 框选截图"
        };
        SetStyle(ControlStyles.Opaque, true);
        preview = new CapturePreview(desktop, DeviceDpi);
        windows = CaptureWindows.Snapshot(bounds, includedWindow, includedMainWindow);
        dragThreshold = new Size(Math.Max(Px(4), SystemInformation.DragSize.Width), Math.Max(Px(4), SystemInformation.DragSize.Height));
        var cursor = Native.CursorPoint(); current = new Point(cursor.X - bounds.X, cursor.Y - bounds.Y);
        displayedSelection = windows.At(current);
        hintBounds = HintBounds(current);
        frameTimer.Tick += (_, _) => FlushPreview();
        toolbar.Padding = new Padding(Px(8)); toolbar.Margin = Padding.Empty;
        AddTool("画笔", CaptureTool.Pen, "画笔标注（P）");
        AddTool("箭头", CaptureTool.Arrow, "箭头标注（A）");
        AddTool("矩形", CaptureTool.Rectangle, "矩形框选标注（R）");
        AddTool("椭圆", CaptureTool.Ellipse, "椭圆圈选标注（O）");
        AddTool("马赛克", CaptureTool.Mosaic, "拖动区域打码（M）");
        AddTool("文字", CaptureTool.Text, "单击输入文字（T）");
        AddTool("序号", CaptureTool.Step, "单击放置序号（N）");
        foreach (var color in new[] { (Color.FromArgb(255, 69, 58), "红色"), (Color.FromArgb(0, 113, 227), "蓝色"), (Color.FromArgb(48, 176, 79), "绿色"), (Color.FromArgb(255, 204, 0), "黄色") })
        {
            var button = new CaptureColorButton(color.Item1, color.Item2) { Size = new Size(Px(25), Px(32)), Margin = new Padding(Px(1), Px(2), Px(1), Px(2)), FlatStyle = FlatStyle.Flat, Selected = color.Item1 == ink };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) => { ink = button.ColorValue; foreach (var item in colors) { item.Selected = item == button; item.Invalidate(); } };
            colors.Add(button); toolbar.Controls.Add(button); tips.SetToolTip(button, color.Item2);
        }
        undo = AddAction("撤销", 50, Undo); undo.Enabled = false; tips.SetToolTip(undo, "撤销上一步标注（Ctrl + Z）");
        AddAction("重选", 50, ResetSelection);
        tips.SetToolTip(AddAction("取字", 50, () => Confirm(CaptureAction.CopyText)), "离线识别并复制选区文字");
        tips.SetToolTip(AddAction("贴图", 50, () => Confirm(CaptureAction.Pin)), "贴到桌面（Ctrl + T）");
        tips.SetToolTip(AddAction("保存", 50, SaveSelection), "保存 PNG（Ctrl + S）");
        AddAction("复制 Enter", 88, () => Confirm(CaptureAction.CopyImage), true);
        var cancel = AddAction("×", 34, Close); cancel.AccessibleName = "取消截图"; tips.SetToolTip(cancel, "取消（Esc / 右键）");
        Controls.Add(toolbar);
    }

    int Px(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96d));
    Button AddAction(string text, int width, Action action, bool primary = false)
    {
        var button = Theme.Button(text, primary);
        button.Size = new Size(Px(width), Px(32)); button.Margin = new Padding(Px(2)); button.Font = Theme.Font(9);
        button.Click += (_, _) => action(); toolbar.Controls.Add(button); return button;
    }
    void AddTool(string title, CaptureTool value, string description)
    {
        var button = AddAction(title, 50, () => SetTool(value)); toolButtons[value] = button; tips.SetToolTip(button, description);
    }
    void SetTool(CaptureTool value)
    {
        FinishText(true);
        tool = value;
        foreach (var entry in toolButtons)
        {
            entry.Value.BackColor = entry.Key == value ? Theme.Light : Theme.Surface;
            entry.Value.ForeColor = entry.Key == value ? Theme.Accent : Theme.Ink;
            entry.Value.Invalidate();
        }
        Cursor = value == CaptureTool.None ? Cursors.Default : crosshair.Value;
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Native.SetWindowPos(Handle, new IntPtr(-1), virtualBounds.X, virtualBounds.Y, virtualBounds.Width, virtualBounds.Height, 0x0040);
        Activate();
    }
    Point LocalPoint(MouseEventArgs e) => new(Math.Clamp(e.X, 0, desktop.Width), Math.Clamp(e.Y, 0, desktop.Height));
    Point DrawingPoint(Point point) => new(Math.Clamp(point.X, selected.Left, selected.Right - 1), Math.Clamp(point.Y, selected.Top, selected.Bottom - 1));
    public static Bitmap CaptureDesktop(Rectangle bounds)
    {
        var bitmap = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }
    public static Rectangle Selection(Point a, Point b, Size limit) => Rectangle.Intersect(
        new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)), new Rectangle(Point.Empty, limit));
    public static Bitmap Crop(Bitmap image, Rectangle rectangle) => image.Clone(rectangle, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
    public static Bitmap Render(Bitmap image, Rectangle rectangle, IEnumerable<CaptureMark> annotations)
    {
        var result = Crop(image, rectangle);
        try
        {
            using var graphics = Graphics.FromImage(result); graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var renderer = new CaptureAnnotations(image);
            renderer.Draw(graphics, rectangle, rectangle, annotations, null, new Point(-rectangle.X, -rectangle.Y));
            return result;
        }
        catch { result.Dispose(); throw; }
    }
    public static Rectangle PlaceToolbar(Rectangle selection, Size size, Rectangle area, int gap)
    {
        int y = selection.Bottom + gap;
        if (y + size.Height > area.Bottom - gap) y = selection.Top - size.Height - gap;
        return WindowSizing.Fit(size, new Point(selection.Right - size.Width, y), area, gap);
    }
    void ShowToolbar()
    {
        var point = new Point(virtualBounds.X + current.X, virtualBounds.Y + current.Y);
        var area = Screen.FromPoint(point).WorkingArea; area.Offset(-virtualBounds.X, -virtualBounds.Y);
        var size = toolbar.MeasureForWidth(Math.Max(1, area.Width - Px(8) * 2));
        toolbar.Bounds = PlaceToolbar(selected, size, area, Px(8));
        toolbar.Visible = true; toolbar.BringToFront(); toolbar.PerformLayout();
    }
    Rectangle HintBounds(Point local)
    {
        var screen = Screen.FromPoint(new Point(local.X + virtualBounds.X, local.Y + virtualBounds.Y)).Bounds;
        int width = Math.Min(Px(680), screen.Width - Px(40));
        return new Rectangle(screen.X - virtualBounds.X + (screen.Width - width) / 2, screen.Y - virtualBounds.Y + Px(28), width, Px(45));
    }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) => preview.Draw(e.Graphics, e.ClipRectangle, displayedSelection, hintBounds, marks, activeMark, initialAction);
    void QueueFrame(Rectangle inkDamage = default)
    {
        framePending = true;
        if (!inkDamage.IsEmpty) pendingInk = pendingInk.IsEmpty ? inkDamage : Rectangle.Union(pendingInk, inkDamage);
        // Do not restart a pending timer: high-rate mouse events must not postpone a frame.
        if (!frameTimer.Enabled) frameTimer.Start();
    }
    void FlushPreview()
    {
        frameTimer.Stop();
        if (!framePending) return;
        framePending = false;
        var next = selectionReady ? selected : dragging ? Selection(origin, current, desktop.Size) : pointerDown ? pressedSuggestion : windows.At(current);
        using var damage = preview.Changes(displayedSelection, next);
        if (!pendingInk.IsEmpty) { damage.Union(pendingInk); pendingInk = Rectangle.Empty; }
        var nextHint = selectionReady ? Rectangle.Empty : HintBounds(current);
        if (hintBounds != nextHint)
        {
            if (!hintBounds.IsEmpty) damage.Union(Rectangle.Inflate(hintBounds, 2, 2));
            if (!nextHint.IsEmpty) damage.Union(Rectangle.Inflate(nextHint, 2, 2));
        }
        displayedSelection = next; hintBounds = nextHint;
        Invalidate(damage, false);
    }
    void UpdateMark(Point point)
    {
        if (activeMark == null) return;
        var before = activeMark.Bounds; var previous = activeMark.Points[^1];
        activeMark.Update(point);
        if (activeMark.Tool == CaptureTool.Pen)
        {
            int padding = (int)Math.Ceiling(activeMark.Width / 2) + 2;
            var segment = new Rectangle(Math.Min(previous.X, point.X), Math.Min(previous.Y, point.Y), Math.Abs(previous.X - point.X) + 1, Math.Abs(previous.Y - point.Y) + 1);
            QueueFrame(Rectangle.Inflate(segment, padding, padding));
        }
        else QueueFrame(Rectangle.Union(before, activeMark.Bounds));
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right)
        {
            if (textEditor != null) FinishText(false);
            else Close();
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (textEditor != null) { FinishText(true); return; }
        var point = LocalPoint(e);
        if (!selectionReady)
        {
            origin = current = point; pointerDown = true; dragging = false;
            pressedSuggestion = windows.At(point); Capture = true; toolbar.Hide(); QueueFrame();
        }
        else if (tool != CaptureTool.None && selected.Contains(point))
        {
            if (tool == CaptureTool.Text) StartText(point);
            else if (tool == CaptureTool.Step)
                AddMark(CaptureMark.Step(ink, Px(14), point, CaptureMark.NextStep(marks), selected));
            else
            {
                activeMark = new CaptureMark(tool, ink, Math.Max(2, 3 * DeviceDpi / 96f), DrawingPoint(point));
                Capture = true; QueueFrame(activeMark.Bounds);
            }
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pointerDown)
        {
            var point = LocalPoint(e);
            if (point != current)
            {
                current = point;
                if (!dragging && CaptureWindows.IsDrag(origin, current, dragThreshold)) dragging = true;
                QueueFrame();
            }
        }
        else if (activeMark != null) UpdateMark(DrawingPoint(LocalPoint(e)));
        else if (selectionReady) Cursor = tool != CaptureTool.None && selected.Contains(LocalPoint(e)) ? crosshair.Value : Cursors.Default;
        else { var point = LocalPoint(e); if (point != current) { current = point; QueueFrame(); } }
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e); if (e.Button != MouseButtons.Left) return;
        if (activeMark != null)
        {
            UpdateMark(DrawingPoint(LocalPoint(e)));
            if (activeMark.HasContent) marks.Add(activeMark);
            activeMark = null; Capture = false; undo.Enabled = marks.Count > 0; FlushPreview(); return;
        }
        if (!pointerDown) return;
        current = LocalPoint(e);
        if (!dragging && CaptureWindows.IsDrag(origin, current, dragThreshold)) dragging = true;
        selected = dragging ? Selection(origin, current, desktop.Size) : pressedSuggestion;
        pointerDown = dragging = false; Capture = false;
        if (selected.Width < 4 || selected.Height < 4) { selected = Rectangle.Empty; QueueFrame(); FlushPreview(); return; }
        selectionReady = true;
        if (initialAction != CaptureAction.CopyImage) { Confirm(initialAction); return; }
        SetTool(CaptureTool.None); QueueFrame(); FlushPreview(); ShowToolbar();
    }
    void AddMark(CaptureMark mark)
    {
        marks.Add(mark);
        undo.Enabled = true;
        QueueFrame(mark.Bounds);
        FlushPreview();
    }

    void StartText(Point point)
    {
        int left = Math.Min(point.X, Math.Max(selected.Left, selected.Right - Px(112)));
        int top = Math.Min(point.Y, Math.Max(selected.Top, selected.Bottom - Px(52)));
        var editor = new TextBox
        {
            AccessibleName = "截图文字标注", BorderStyle = BorderStyle.None, Multiline = true, AcceptsReturn = true,
            ForeColor = ink, BackColor = Theme.Surface, Font = Theme.Font(Px(17), unit: GraphicsUnit.Pixel),
            Bounds = new Rectangle(left, top, Math.Min(Px(250), selected.Right - left), Math.Min(Px(85), selected.Bottom - top))
        };
        textEditor = editor;
        Controls.Add(editor);
        editor.LostFocus += (_, _) =>
        {
            if (textEditor != editor || !IsHandleCreated) return;
            BeginInvoke(() =>
            {
                if (textEditor == editor && !editor.Focused) FinishText(true);
            });
        };
        editor.BringToFront();
        tips.SetToolTip(editor, "Ctrl + Enter 确认 · Esc 取消");
        editor.Focus();
    }

    void FinishText(bool commit)
    {
        if (textEditor is not { } editor) return;
        textEditor = null;
        string text = editor.Text.TrimEnd();
        var bounds = editor.Bounds;
        var font = editor.Font;
        var color = editor.ForeColor;
        tips.SetToolTip(editor, null);
        Controls.Remove(editor);
        editor.Dispose();
        font.Dispose();
        if (commit && !string.IsNullOrWhiteSpace(text)) AddMark(CaptureMark.Text(color, Px(17), bounds, text));
        Invalidate(bounds, false);
    }

    void Undo()
    {
        FinishText(true);
        if (activeMark != null) { QueueFrame(activeMark.Bounds); activeMark = null; Capture = false; }
        else if (marks.Count > 0) { QueueFrame(marks[^1].Bounds); marks.RemoveAt(marks.Count - 1); }
        undo.Enabled = marks.Count > 0; FlushPreview();
    }
    void ResetSelection()
    {
        FinishText(false);
        selectionReady = pointerDown = dragging = false; activeMark = null; marks.Clear(); selected = pressedSuggestion = Rectangle.Empty;
        var cursor = Native.CursorPoint(); current = new Point(cursor.X - virtualBounds.X, cursor.Y - virtualBounds.Y);
        Capture = false; toolbar.Hide(); undo.Enabled = false; SetTool(CaptureTool.None); Cursor = crosshair.Value; QueueFrame(); FlushPreview();
    }
    bool CanComplete => selectionReady && !pointerDown && !dragging && activeMark == null;

    void Confirm(CaptureAction action)
    {
        if (!CanComplete) return;
        FinishText(true);
        Result = action is CaptureAction.CopyText or CaptureAction.Translate ? Crop(desktop, selected) : Render(desktop, selected, marks);
        Action = action;
        DialogResult = DialogResult.OK; Close();
    }

    void SaveSelection()
    {
        if (!CanComplete) return;
        FinishText(true);
        try
        {
            using var image = Render(desktop, selected, marks);
            SavedPath = CaptureImageFile.SavePng(this, image);
            if (SavedPath == null) return;
            Action = CaptureAction.Save;
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception e) { MessageBox.Show(this, "保存截图失败：" + e.GetBaseException().Message, "拾译"); }
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (textEditor != null)
        {
            if (keyData == Keys.Escape) { FinishText(false); return true; }
            if (keyData == (Keys.Control | Keys.Enter)) { FinishText(true); return true; }
            if (keyData is not ((Keys.Control | Keys.S) or (Keys.Control | Keys.T)))
                return base.ProcessCmdKey(ref message, keyData);
        }
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == Keys.Enter) { Confirm(initialAction); return true; }
        if (selectionReady)
        {
            if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
            if (keyData == (Keys.Control | Keys.S)) { SaveSelection(); return true; }
            if (keyData == (Keys.Control | Keys.T)) { Confirm(CaptureAction.Pin); return true; }
            var next = keyData switch
            {
                Keys.P => CaptureTool.Pen, Keys.A => CaptureTool.Arrow, Keys.R => CaptureTool.Rectangle,
                Keys.O => CaptureTool.Ellipse, Keys.M => CaptureTool.Mosaic, Keys.T => CaptureTool.Text,
                Keys.N => CaptureTool.Step, _ => CaptureTool.None
            };
            if (next != CaptureTool.None) { SetTool(next); return true; }
        }
        return base.ProcessCmdKey(ref message, keyData);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { FinishText(false); frameTimer.Dispose(); preview.Dispose(); tips.Dispose(); crosshair.Dispose(); }
        base.Dispose(disposing);
    }
}
