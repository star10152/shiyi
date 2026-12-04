using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Shiyi;

// Opaque, unscaled screen pixels can use a GDI copy instead of the GDI+ image
// conversion/compositing pipeline on every mouse frame.
internal sealed class CaptureSurface : IDisposable
{
    IntPtr dc, bitmap, previous;
    public CaptureSurface(Bitmap source)
    {
        try
        {
            dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) throw new Win32Exception();
            bitmap = source.GetHbitmap(Color.Black);
            previous = SelectObject(dc, bitmap);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1)) throw new Win32Exception();
        }
        catch { Dispose(); throw; }
    }
    public void CopyTo(IntPtr destination, Rectangle patch) =>
        BitBlt(destination, patch.X, patch.Y, patch.Width, patch.Height, dc, patch.X, patch.Y, 0x00CC0020);
    public void Dispose()
    {
        if (dc != IntPtr.Zero && previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(dc, previous);
        if (bitmap != IntPtr.Zero) { DeleteObject(bitmap); bitmap = IntPtr.Zero; }
        if (dc != IntPtr.Zero) { DeleteDC(dc); dc = IntPtr.Zero; }
    }
    [DllImport("gdi32.dll", SetLastError = true)] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll", SetLastError = true)] static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);
}
