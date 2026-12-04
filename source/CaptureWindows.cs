using System.Runtime.InteropServices;
using System.Text;

namespace Shiyi;

// Capture the visible top-level windows once, before the screenshot overlay is
// shown. Hovering only searches this snapshot; it never hit-tests the overlay or
// enumerates other processes on every mouse event.
internal sealed class CaptureWindows
{
    readonly Rectangle[] windows, monitors;
    public CaptureWindows(IEnumerable<Rectangle> windows, IEnumerable<Rectangle> monitors, Rectangle virtualBounds)
    {
        Rectangle Local(Rectangle rectangle)
        {
            rectangle.Intersect(virtualBounds);
            if (rectangle.Width <= 0 || rectangle.Height <= 0) return Rectangle.Empty;
            rectangle.Offset(-virtualBounds.X, -virtualBounds.Y); return rectangle;
        }
        this.windows = windows.Select(Local).Where(r => !r.IsEmpty).ToArray();
        this.monitors = monitors.Select(Local).Where(r => !r.IsEmpty).ToArray();
    }
    public Rectangle At(Point local)
    {
        foreach (var window in windows) if (window.Contains(local)) return window;
        foreach (var monitor in monitors) if (monitor.Contains(local)) return monitor;
        return Rectangle.Empty;
    }
    public static bool IsDrag(Point origin, Point current, Size threshold) =>
        Math.Abs(current.X - origin.X) >= Math.Max(1, threshold.Width) || Math.Abs(current.Y - origin.Y) >= Math.Max(1, threshold.Height);

    public static CaptureWindows Snapshot(Rectangle virtualBounds, IntPtr includedWindow = default, IntPtr includedMainWindow = default)
    {
        var rectangles = new List<Rectangle>();
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window)) return true;
            Native.GetWindowThreadProcessId(window, out uint process);
            if (process == Environment.ProcessId && window != includedWindow && window != includedMainWindow) return true;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            var name = new StringBuilder(128); GetClassName(window, name, name.Capacity);
            string windowClass = name.ToString();
            // The Windows handwriting surface can cover a monitor even while visually empty.
            if (windowClass.StartsWith("ShellHandwritingCanvas {", StringComparison.Ordinal)) return true;
            if (windowClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "tooltips_class32") return true;
            if (DwmGetWindowAttribute(window, 9, out Bounds frame, Marshal.SizeOf<Bounds>()) != 0 && !GetWindowRect(window, out frame)) return true;
            var rectangle = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
            if (rectangle.Width >= 4 && rectangle.Height >= 4) rectangles.Add(rectangle);
            return true;
        }, IntPtr.Zero);
        return new CaptureWindows(rectangles, Screen.AllScreens.Select(screen => screen.Bounds), virtualBounds);
    }

    delegate bool EnumWindowProc(IntPtr window, IntPtr parameter);
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowProc callback, IntPtr parameter);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Bounds bounds);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Bounds value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
}
