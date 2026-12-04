using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Shiyi;

internal sealed class PinnedImageForm : Form
{
    const int BorderWidth = 1;
    readonly Bitmap image;
    readonly ContextMenuStrip menu = new();
    readonly Rectangle initialBounds;
    Point dragOrigin, windowOrigin;
    bool dragging;
    double scale = 1;

    public PinnedImageForm(Bitmap screenshot, Point screenLocation)
    {
        image = (Bitmap)screenshot.Clone();
        Text = "拾译 · 贴图";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false; TopMost = true; DoubleBuffered = true; KeyPreview = true;
        SetStyle(ControlStyles.StandardDoubleClick, true);
        BackColor = Theme.Border;
        Cursor = Cursors.SizeAll;
        initialBounds = BoundsAt(image.Size, screenLocation, scale);
        Bounds = initialBounds;

        menu.Items.Add("复制图片", null, async (_, _) =>
        {
            try
            {
                using var copy = (Bitmap)image.Clone();
                await ClipboardService.RetryAsync(() => Clipboard.SetImage(copy));
            }
            catch (Exception e) { ReportError("复制图片失败", e); }
        });
        menu.Items.Add("保存 PNG", null, (_, _) =>
        {
            try { CaptureImageFile.SavePng(this, image); }
            catch (Exception e) { ReportError("保存贴图失败", e); }
        });
        menu.Items.Add("100% 原始尺寸", null, (_, _) => SetScale(1, new Point(Left + BorderWidth, Top + BorderWidth)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("关闭贴图", null, (_, _) => Close());
        ContextMenuStrip = menu;
    }

    internal static Rectangle BoundsAt(Size imageSize, Point imageLocation, double scale)
    {
        int width = Math.Max(1, (int)Math.Round(imageSize.Width * scale));
        int height = Math.Max(1, (int)Math.Round(imageSize.Height * scale));
        return new Rectangle(imageLocation.X - BorderWidth, imageLocation.Y - BorderWidth, width + 2 * BorderWidth, height + 2 * BorderWidth);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Align the image pixels to the original screen coordinates, including
        // selections on monitors left of or above the primary monitor.
        Bounds = initialBounds;
        Activate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var target = Rectangle.Inflate(ClientRectangle, -BorderWidth, -BorderWidth);
        if (scale == 1) e.Graphics.DrawImageUnscaled(image, target.Location);
        else
        {
            e.Graphics.InterpolationMode = scale > 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(image, target, new Rectangle(Point.Empty, image.Size), GraphicsUnit.Pixel);
        }
    }

    internal void SetScale(double requested, Point anchor)
    {
        var next = Math.Clamp(requested, 0.25, 4);
        if (next == scale) return;
        var imageLocation = new Point(Left + BorderWidth, Top + BorderWidth);
        var nextLocation = new Point(anchor.X - (int)Math.Round((anchor.X - imageLocation.X) * next / scale),
            anchor.Y - (int)Math.Round((anchor.Y - imageLocation.Y) * next / scale));
        scale = next;
        Bounds = BoundsAt(image.Size, nextLocation, scale);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        SetScale(scale * Math.Pow(1.25, e.Delta / 120d), PointToScreen(e.Location));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        dragOrigin = Native.CursorPoint(); windowOrigin = Location; dragging = true; Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        var point = Native.CursorPoint();
        Location = new Point(windowOrigin.X + point.X - dragOrigin.X, windowOrigin.Y + point.Y - dragOrigin.Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) dragging = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left) Close();
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref message, keyData);
    }

    void ReportError(string operation, Exception error)
    {
        if (!IsDisposed) MessageBox.Show(this, operation + "：" + error.GetBaseException().Message, "拾译");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { menu.Dispose(); image.Dispose(); }
        base.Dispose(disposing);
    }
}

internal static class CaptureImageFile
{
    public static string? SavePng(IWin32Window owner, Bitmap image)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "保存拾译截图",
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = "png",
            FileName = $"拾译截图_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            RestoreDirectory = true
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        WritePng(dialog.FileName, image);
        return dialog.FileName;
    }

    internal static void WritePng(string path, Bitmap image)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".shiyi-{Guid.NewGuid():N}.tmp");
        try
        {
            image.Save(temporary, ImageFormat.Png);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
