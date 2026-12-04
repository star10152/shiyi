using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;

namespace Shiyi;

internal enum CaptureTool { None, Pen, Arrow, Rectangle, Ellipse, Mosaic, Text, Step }

internal sealed class CaptureMark(CaptureTool tool, Color color, float width, Point start)
{
    public CaptureTool Tool { get; } = tool;
    public Color Color { get; } = color;
    public float Width { get; } = width;
    public List<Point> Points { get; } = new() { start };
    string? label;
    Rectangle labelBounds;
    internal int StepNumber { get; private init; }

    public static CaptureMark Text(Color color, float fontSize, Rectangle bounds, string value) =>
        new(CaptureTool.Text, color, fontSize, bounds.Location) { label = value, labelBounds = bounds };

    public static CaptureMark Step(Color color, float fontSize, Point center, int number, Rectangle selection)
    {
        string text = number.ToString(CultureInfo.InvariantCulture);
        int diameter = (int)Math.Ceiling(fontSize * Math.Max(2f, 0.7f * text.Length + 0.7f));
        int left = Math.Clamp(center.X - diameter / 2, selection.Left, Math.Max(selection.Left, selection.Right - diameter));
        int top = Math.Clamp(center.Y - diameter / 2, selection.Top, Math.Max(selection.Top, selection.Bottom - diameter));
        return new(CaptureTool.Step, color, fontSize, center)
        {
            label = text, labelBounds = new Rectangle(left, top, diameter, diameter), StepNumber = number
        };
    }

    public static int NextStep(IReadOnlyList<CaptureMark> marks)
    {
        for (int i = marks.Count - 1; i >= 0; i--)
            if (marks[i].Tool == CaptureTool.Step) return marks[i].StepNumber + 1;
        return 1;
    }

    public Rectangle MosaicArea => pathBounds;
    Rectangle pathBounds = new(start.X, start.Y, 1, 1);
    public Rectangle Bounds
    {
        get
        {
            if (Tool is CaptureTool.Text or CaptureTool.Step) return Rectangle.Inflate(labelBounds, 2, 2);
            if (Tool == CaptureTool.Mosaic) return pathBounds;
            int inflate = Tool == CaptureTool.Arrow ? (int)Math.Ceiling(Math.Clamp(Width * 4.5f, 12f, 26f)) + 4 : (int)Math.Ceiling(Width / 2) + 2;
            return Rectangle.Inflate(pathBounds, inflate, inflate);
        }
    }
    public void Update(Point point)
    {
        if (Tool == CaptureTool.Pen) { if (Points[^1] != point) Points.Add(point); pathBounds = Rectangle.Union(pathBounds, new Rectangle(point.X, point.Y, 1, 1)); }
        else if (Points.Count == 1) Points.Add(point);
        else Points[1] = point;
        if (Tool != CaptureTool.Pen) pathBounds = new Rectangle(Math.Min(start.X, point.X), Math.Min(start.Y, point.Y), Math.Abs(start.X - point.X) + 1, Math.Abs(start.Y - point.Y) + 1);
    }
    public bool HasContent => Tool is CaptureTool.Pen or CaptureTool.Step || (Tool == CaptureTool.Text && !string.IsNullOrWhiteSpace(label))
        || (Tool == CaptureTool.Arrow && Points.Count > 1 && (Math.Abs(Points[1].X - Points[0].X) >= 3 || Math.Abs(Points[1].Y - Points[0].Y) >= 3))
        || (Points.Count > 1 && Math.Abs(Points[1].X - Points[0].X) >= 2 && Math.Abs(Points[1].Y - Points[0].Y) >= 2);
    public void Draw(Graphics graphics, Point offset)
    {
        if (Tool == CaptureTool.Mosaic) return;
        if (Tool is CaptureTool.Text or CaptureTool.Step)
        {
            DrawLabel(graphics, offset);
            return;
        }
        using var pen = new Pen(Color, Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var points = Points.Select(p => new Point(p.X + offset.X, p.Y + offset.Y)).ToArray();
        if (Tool == CaptureTool.Pen)
        {
            if (points.Length > 1) graphics.DrawLines(pen, points);
            else { using var brush = new SolidBrush(Color); graphics.FillEllipse(brush, points[0].X - Width / 2, points[0].Y - Width / 2, Width, Width); }
            return;
        }
        if (points.Length < 2) return;
        if (Tool == CaptureTool.Arrow)
        {
            float dx = points[1].X - points[0].X, dy = points[1].Y - points[0].Y;
            float length = MathF.Sqrt(dx * dx + dy * dy);
            if (length < 2f) return;
            float ux = dx / length, uy = dy / length;
            float headLen = Math.Min(length * 0.65f, Math.Clamp(Width * 4.5f, 12f, 26f));
            float headHalf = headLen * 0.44f;
            var shaftEnd = new PointF(points[1].X - ux * (headLen * 0.72f), points[1].Y - uy * (headLen * 0.72f));
            graphics.DrawLine(pen, points[0], shaftEnd);
            var tip = new PointF(points[1].X, points[1].Y);
            var left = new PointF(points[1].X - ux * headLen - uy * headHalf, points[1].Y - uy * headLen + ux * headHalf);
            var right = new PointF(points[1].X - ux * headLen + uy * headHalf, points[1].Y - uy * headLen - ux * headHalf);
            var notch = new PointF(points[1].X - ux * (headLen * 0.76f), points[1].Y - uy * (headLen * 0.76f));
            using var brush = new SolidBrush(Color);
            graphics.FillPolygon(brush, new[] { tip, left, notch, right });
            return;
        }
        var bounds = new Rectangle(Math.Min(points[0].X, points[1].X), Math.Min(points[0].Y, points[1].Y), Math.Abs(points[0].X - points[1].X), Math.Abs(points[0].Y - points[1].Y));
        if (bounds.Width < 1 || bounds.Height < 1) return;
        if (Tool == CaptureTool.Rectangle) graphics.DrawRectangle(pen, bounds);
        else if (Tool == CaptureTool.Ellipse) graphics.DrawEllipse(pen, bounds);
    }

    void DrawLabel(Graphics graphics, Point offset)
    {
        var bounds = labelBounds;
        bounds.Offset(offset);
        var previous = graphics.TextRenderingHint;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var style = Tool == CaptureTool.Step ? FontStyle.Bold : FontStyle.Regular;
        using var font = Theme.Font(Width, style, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color);
        if (Tool == CaptureTool.Step)
        {
            graphics.FillEllipse(brush, bounds);
            using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.DrawString(label, font, Brushes.White, bounds, centered);
        }
        else graphics.DrawString(label, font, brush, bounds);
        graphics.TextRenderingHint = previous;
    }
}

internal sealed class CaptureToolbar : FlowLayoutPanel
{
    public CaptureToolbar() { DoubleBuffered = true; BackColor = Theme.Surface; WrapContents = true; }
    public Size MeasureForWidth(int maxWidth)
    {
        int width = Math.Min(maxWidth, Padding.Horizontal + Controls.Cast<Control>().Sum(control => control.Width + control.Margin.Horizontal));
        int rowWidth = 0, rowHeight = 0, height = Padding.Vertical;
        foreach (Control control in Controls)
        {
            int itemWidth = control.Width + control.Margin.Horizontal;
            if (rowWidth > 0 && rowWidth + itemWidth > width - Padding.Horizontal)
            {
                height += rowHeight;
                rowWidth = rowHeight = 0;
            }
            rowWidth += itemWidth;
            rowHeight = Math.Max(rowHeight, control.Height + control.Margin.Vertical);
        }
        return new Size(width, height + rowHeight);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e); if (Width < 20 || Height < 20) return;
        using var shape = Theme.Round(new Rectangle(0, 0, Width, Height), 12 * DeviceDpi / 96);
        var old = Region; Region = new Region(shape); old?.Dispose();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 12 * DeviceDpi / 96);
        using var pen = new Pen(Theme.Border); e.Graphics.DrawPath(pen, shape);
    }
}

internal sealed class CaptureColorButton : Button
{
    public Color ColorValue { get; }
    public bool Selected { get; set; }
    public CaptureColorButton(Color color, string name)
    { ColorValue = color; AccessibleName = name; Text = name[..1]; Cursor = Cursors.Hand; DoubleBuffered = true; }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Parent == null) { e.Graphics.Clear(Theme.Surface); return; }
        var state = e.Graphics.Save(); e.Graphics.TranslateTransform(-Left, -Top);
        var background = new PaintEventArgs(e.Graphics, new Rectangle(Left, Top, Width, Height));
        InvokePaintBackground(Parent, background); InvokePaint(Parent, background); e.Graphics.Restore(state);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        OnPaintBackground(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int diameter = Math.Max(10, Math.Min(Width, Height) - 12);
        var circle = new Rectangle((Width - diameter) / 2, (Height - diameter) / 2, diameter, diameter);
        using var brush = new SolidBrush(ColorValue); e.Graphics.FillEllipse(brush, circle);
        if (Selected || Focused) { circle.Inflate(3, 3); using var pen = new Pen(Theme.Accent, 2); e.Graphics.DrawEllipse(pen, circle); }
    }
}
