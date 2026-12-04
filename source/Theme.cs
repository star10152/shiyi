using System.Drawing.Drawing2D;

namespace Shiyi;

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(247, 244, 238);
    public static readonly Color Ink = Color.FromArgb(43, 38, 32);
    public static readonly Color Muted = Color.FromArgb(122, 112, 100);
    public static readonly Color Accent = Color.FromArgb(156, 99, 50);
    public static readonly Color Highlight = Color.FromArgb(130, 81, 42);
    public static readonly Color Light = Color.FromArgb(243, 231, 216);
    public static readonly Color Border = Color.FromArgb(228, 221, 208);
    public static readonly Color Sidebar = Color.FromArgb(239, 234, 225);
    public static readonly Color Surface = Color.FromArgb(255, 253, 249);
    public static Font Font(float size = 10, FontStyle style = FontStyle.Regular, GraphicsUnit unit = GraphicsUnit.Point) => new("Microsoft YaHei UI", size, style, unit);
    public static Label Label(string text, float size = 10, Color? color = null, FontStyle style = FontStyle.Regular) => new()
    { Text = text, Font = Font(size, style), ForeColor = color ?? Ink, AutoSize = true, BackColor = Color.Transparent };
    public static Button Button(string text, bool primary = false) => new FlatButton
    { Text = text, BackColor = primary ? Accent : Surface, ForeColor = primary ? Color.White : Ink, Font = Font(10, primary ? FontStyle.Bold : FontStyle.Regular), Cursor = Cursors.Hand, Height = 40, FlatStyle = FlatStyle.Flat, TabStop = true };
    public static GraphicsPath Round(Rectangle rectangle, int radius)
        => Round((RectangleF)rectangle, radius);
    public static GraphicsPath Round(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Max(1, Math.Min(radius * 2, Math.Min(rectangle.Width, rectangle.Height)));
        path.AddArc(rectangle.X, rectangle.Y, d, d, 180, 90); path.AddArc(rectangle.Right - d, rectangle.Y, d, d, 270, 90);
        path.AddArc(rectangle.Right - d, rectangle.Bottom - d, d, d, 0, 90); path.AddArc(rectangle.X, rectangle.Bottom - d, d, d, 90, 90); path.CloseFigure(); return path;
    }
}

internal sealed class FlatButton : Button
{
    bool hovering, pressed;
    public FlatButton()
    {
        FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        // A window Region has a binary edge and cannot retain antialiased pixels.
        // Keep the control rectangular and blend its painted curve into its parent.
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) { pressed = true; Invalidate(); } }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); if (e.KeyCode == Keys.Space) { pressed = false; Invalidate(); } }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); pressed = false; Invalidate(); }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Parent == null) { e.Graphics.Clear(Theme.Background); return; }
        var state = e.Graphics.Save(); e.Graphics.SetClip(e.ClipRectangle, CombineMode.Intersect); e.Graphics.TranslateTransform(-Left, -Top);
        var dirty = e.ClipRectangle; dirty.Offset(Left, Top);
        var background = new PaintEventArgs(e.Graphics, dirty);
        InvokePaintBackground(Parent, background); InvokePaint(Parent, background); e.Graphics.Restore(state);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 6 || Height < 6) return;
        // ButtonBase is Opaque: real WM_PAINT skips OnPaintBackground (unlike
        // DrawToBitmap). Initialize the buffer's corners on every paint so a
        // partial repaint cannot expose another control's old pixels.
        OnPaintBackground(e);
        e.Graphics.SetClip(e.ClipRectangle, CombineMode.Intersect);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float scale = DeviceDpi / 96f, inset = Math.Max(1.25f, 1.25f * scale);
        var bounds = new RectangleF(inset, inset, Width - inset * 2, Height - inset * 2 - .5f * scale);
        float radius = Math.Max(2, Math.Min(bounds.Height / 2, 8 * scale));
        using var shape = Theme.Round(bounds, radius);
        bool dark = BackColor.GetBrightness() < .45;
        Color face = !Enabled ? Color.FromArgb(236, 231, 222) : pressed ? ControlPaint.Dark(BackColor, .10f)
            : hovering ? (dark ? ControlPaint.Dark(BackColor, .06f) : Theme.Sidebar) : BackColor;
        using var fill = new SolidBrush(face);
        e.Graphics.FillPath(fill, shape);
        using var stroke = new Pen(dark && Enabled ? face : Theme.Border, Math.Max(1, scale));
        e.Graphics.DrawPath(stroke, shape);
        if (Focused && ShowFocusCues)
        {
            var inner = RectangleF.Inflate(bounds, -3 * scale, -3 * scale);
            if (inner.Width > 0 && inner.Height > 0)
            {
                using var outline = Theme.Round(inner, radius - 2 * scale);
                using var focus = new Pen(dark ? Color.White : Theme.Accent, Math.Max(1, scale));
                e.Graphics.DrawPath(focus, outline);
            }
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Color.FromArgb(160, 150, 138), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
