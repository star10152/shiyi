using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Shiyi;

// The desktop never changes during a capture. Blend its dimmed copy once, then
// repaint only pixels exposed/covered by a moving selection and its decorations.
internal sealed class CapturePreview : IDisposable
{
    readonly Size desktopSize;
    readonly CaptureAnnotations annotations;
    CaptureSurface? desktop, dimmed;
    readonly Font sizeFont = Theme.Font(9, FontStyle.Bold), hintFont = Theme.Font(10);
    readonly Pen border = new(Theme.Accent, 2);
    readonly SolidBrush panelBrush = new(Theme.Surface);
    readonly Pen panelBorder = new(Theme.Border);
    readonly int labelOffset, labelWidth, labelHeight, radius;
    readonly Matrix identity = new();
    Size lastSize;
    string sizeText = "";

    public CapturePreview(Bitmap desktop, int dpi)
    {
        desktopSize = desktop.Size;
        annotations = new CaptureAnnotations(desktop);
        int Px(int value) => Math.Max(1, (int)Math.Round(value * dpi / 96d));
        labelOffset = Px(29); labelWidth = Px(175); labelHeight = Px(26); radius = Px(12);
        try
        {
            using var cache = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(cache);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.DrawImageUnscaled(desktop, 0, 0);
            graphics.CompositingMode = CompositingMode.SourceOver;
            using var mask = new SolidBrush(Color.FromArgb(130, 12, 15, 20));
            graphics.FillRectangle(mask, new Rectangle(Point.Empty, desktop.Size));
            graphics.Flush();
            this.desktop = new CaptureSurface(desktop); dimmed = new CaptureSurface(cache);
        }
        catch { Dispose(); throw; }
    }

    public Rectangle LabelBounds(Rectangle selection) => selection.Width > 0 && selection.Height > 0
        ? new Rectangle(selection.X, Math.Max(0, selection.Y - labelOffset), labelWidth, labelHeight) : Rectangle.Empty;

    public Region Changes(Rectangle before, Rectangle after)
    {
        if (before == after) { var empty = new Region(); empty.MakeEmpty(); return empty; }
        var damage = new Region(before); damage.Xor(after);
        IncludeBorder(damage, before); IncludeBorder(damage, after);
        damage.Union(LabelBounds(before)); damage.Union(LabelBounds(after));
        damage.Intersect(new Rectangle(Point.Empty, desktopSize));
        return damage;
    }
    static void IncludeBorder(Region damage, Rectangle rectangle)
    {
        if (rectangle.Width <= 0 || rectangle.Height <= 0) return;
        var outer = Rectangle.Inflate(rectangle, 3, 3);
        var inner = Rectangle.Inflate(rectangle, -3, -3);
        using var outline = new Region(outer);
        if (inner.Width > 0 && inner.Height > 0) outline.Exclude(inner);
        damage.Union(outline);
    }

    public void Draw(Graphics graphics, Rectangle clip, Rectangle selection, Rectangle hint, IReadOnlyList<CaptureMark> marks, CaptureMark? active, CaptureAction action = CaptureAction.CopyImage)
    {
        clip.Intersect(new Rectangle(Point.Empty, desktopSize));
        if (clip.Width <= 0 || clip.Height <= 0) return;
        graphics.SmoothingMode = SmoothingMode.None;
        // GDI+ can process a large bounding box even when a sparse clip contains
        // only thin strips. Copy the clip's rectangles explicitly instead.
        using (var patches = graphics.Clip)
        {
            patches.Intersect(clip);
            var scans = patches.GetRegionScans(identity);
            var dc = graphics.GetHdc();
            try
            {
                foreach (var scan in scans)
                {
                    var patch = Rectangle.Ceiling(scan);
                    dimmed!.CopyTo(dc, patch);
                    var exposed = Rectangle.Intersect(selection, patch);
                    if (exposed.Width > 0 && exposed.Height > 0) desktop!.CopyTo(dc, exposed);
                }
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        if (selection.Width > 0 && selection.Height > 0)
        {
            if (marks.Count > 0 || active != null)
            {
                var state = graphics.Save();
                graphics.SetClip(selection, CombineMode.Intersect); graphics.SmoothingMode = SmoothingMode.AntiAlias;
                annotations.Draw(graphics, selection, clip, marks, active, Point.Empty);
                graphics.Restore(state);
            }
            graphics.DrawRectangle(border, selection.X, selection.Y, selection.Width - 1, selection.Height - 1);
            var label = LabelBounds(selection);
            if (label.IntersectsWith(clip))
            {
                DrawPanel(graphics, label, radius / 2);
                if (lastSize != selection.Size) { lastSize = selection.Size; sizeText = $"{selection.Width} × {selection.Height} px"; }
                TextRenderer.DrawText(graphics, sizeText, sizeFont, label, Theme.Ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
            }
        }
        if (!hint.IsEmpty && Rectangle.Inflate(hint, 2, 2).IntersectsWith(clip))
        {
            DrawPanel(graphics, hint, radius);
            string instructions = action switch
            {
                CaptureAction.Translate => "单击选窗口 · 拖动自定义 · 选中后识别并翻译 · Esc 取消",
                CaptureAction.CopyText => "单击选窗口 · 拖动自定义 · 选中后识别并复制文字 · Esc 取消",
                _ => "单击选窗口 · 拖动自定义 · 选中后可标注 · Enter 复制 · Esc 取消"
            };
            TextRenderer.DrawText(graphics, instructions, hintFont, hint, Theme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
        }
    }

    void DrawPanel(Graphics graphics, Rectangle bounds, int cornerRadius)
    {
        using var path = Theme.Round(new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1), cornerRadius);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.FillPath(panelBrush, path);
        graphics.DrawPath(panelBorder, path);
    }

    public void Dispose()
    {
        annotations.Dispose(); desktop?.Dispose(); dimmed?.Dispose(); sizeFont.Dispose(); hintFont.Dispose(); border.Dispose(); panelBrush.Dispose(); panelBorder.Dispose(); identity.Dispose();
    }
}

internal sealed class CaptureAnnotations(Bitmap original) : IDisposable
{
    Bitmap? pixelated;
    Rectangle cachedSelection;

    public void Draw(Graphics graphics, Rectangle selection, Rectangle clip, IEnumerable<CaptureMark> marks, CaptureMark? active, Point offset)
    {
        // Mosaic only the original pixels. Vector marks stay above the mosaic
        // even when they were created before it.
        foreach (var mark in marks) DrawMosaic(mark);
        if (active != null) DrawMosaic(active);
        foreach (var mark in marks)
            if (mark.Bounds.IntersectsWith(clip)) mark.Draw(graphics, offset);
        if (active?.Bounds.IntersectsWith(clip) == true) active.Draw(graphics, offset);

        void DrawMosaic(CaptureMark mark)
        {
            if (mark.Tool != CaptureTool.Mosaic || !mark.HasContent) return;
            var patch = Rectangle.Intersect(Rectangle.Intersect(mark.MosaicArea, selection), clip);
            if (patch.Width < 1 || patch.Height < 1) return;
            var mosaic = GetMosaic(selection);
            var source = patch;
            source.Offset(-selection.X, -selection.Y);
            patch.Offset(offset);
            var state = graphics.Save();
            graphics.SetClip(patch, CombineMode.Intersect);
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(mosaic, patch, source, GraphicsUnit.Pixel);
            graphics.Restore(state);
        }
    }

    Bitmap GetMosaic(Rectangle selection)
    {
        if (pixelated != null && cachedSelection == selection) return pixelated;
        const int block = 11;
        using var small = new Bitmap((selection.Width + block - 1) / block, (selection.Height + block - 1) / block);
        using (var graphics = Graphics.FromImage(small))
        {
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            using var edges = new ImageAttributes();
            edges.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(original, new Rectangle(Point.Empty, small.Size), selection.X, selection.Y,
                selection.Width, selection.Height, GraphicsUnit.Pixel, edges);
        }
        var result = new Bitmap(selection.Width, selection.Height);
        try
        {
            using var graphics = Graphics.FromImage(result);
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(small, new Rectangle(Point.Empty, result.Size), new Rectangle(Point.Empty, small.Size), GraphicsUnit.Pixel);
        }
        catch { result.Dispose(); throw; }
        pixelated?.Dispose();
        pixelated = result;
        cachedSelection = selection;
        return result;
    }

    public void Dispose() => pixelated?.Dispose();
}
