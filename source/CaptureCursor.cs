using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Shiyi;

internal sealed class CaptureCursor : IDisposable
{
    readonly IntPtr handle;
    public Cursor Value { get; }
    public CaptureCursor(int dpi)
    {
        float scale = Math.Max(1, dpi / 96f);
        int size = (int)Math.Ceiling(39 * scale) | 1, middle = size / 2;
        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent); graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var outline = new Pen(Color.White, 6 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var ink = new Pen(Color.FromArgb(20, 20, 23), 3 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float edge = 5 * scale, gap = 5 * scale;
            foreach (var pen in new[] { outline, ink })
            {
                graphics.DrawLine(pen, middle, edge, middle, middle - gap);
                graphics.DrawLine(pen, middle, middle + gap, middle, size - 1 - edge);
                graphics.DrawLine(pen, edge, middle, middle - gap, middle);
                graphics.DrawLine(pen, middle + gap, middle, size - 1 - edge, middle);
            }
            using var white = new SolidBrush(Color.White); using var blue = new SolidBrush(Theme.Accent);
            graphics.FillEllipse(white, middle - 3 * scale, middle - 3 * scale, 6 * scale, 6 * scale);
            graphics.FillEllipse(blue, middle - 1.5f * scale, middle - 1.5f * scale, 3 * scale, 3 * scale);
        }
        IntPtr icon = bitmap.GetHicon(); IconInfo info = default;
        try
        {
            if (!GetIconInfo(icon, out info)) throw new Win32Exception();
            info.IsIcon = false; info.HotspotX = info.HotspotY = middle;
            handle = CreateIconIndirect(ref info);
            if (handle == IntPtr.Zero) throw new Win32Exception();
            try { Value = new Cursor(handle); }
            catch { DestroyCursor(handle); throw; }
        }
        finally
        {
            if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
            if (info.Color != IntPtr.Zero) DeleteObject(info.Color);
            DestroyIcon(icon);
        }
    }
    public void Dispose() { Value.Dispose(); DestroyCursor(handle); }
    [StructLayout(LayoutKind.Sequential)] struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool IsIcon;
        public int HotspotX, HotspotY;
        public IntPtr Mask, Color;
    }
    [DllImport("user32.dll", SetLastError = true)] static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr cursor);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr bitmap);
}
