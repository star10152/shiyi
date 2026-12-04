using System.Runtime.InteropServices;

namespace Shiyi;

internal static class WindowChrome
{
    // The non-activating popup has no system caption. Fit its HWND to the
    // rounded WPF surface; the main window and dialogs use native frames.
    public static void ApplyPopup(Form form, int radius)
    {
        void Shape()
        {
            if (form.IsDisposed || form.Width < 2 || form.Height < 2) return;
            using var path = Theme.Round(new Rectangle(0, 0, form.Width, form.Height), (int)Math.Round(radius * form.DeviceDpi / 96d));
            var old = form.Region; form.Region = new Region(path); old?.Dispose();
        }
        void Material()
        {
            if (!form.IsHandleCreated) return;
            Set(form.Handle, 20, 0); Set(form.Handle, 2, 1); Set(form.Handle, 33, 1);
            Set(form.Handle, 34, unchecked((int)0xfffffffe));
            Set(form.Handle, 36, ColorTranslator.ToWin32(Theme.Ink));
            Set(form.Handle, 38, 1); Shape();
        }
        form.HandleCreated += (_, _) => Material();
        form.SizeChanged += (_, _) => Shape();
        form.DpiChanged += (_, _) => Material();
        if (form.IsHandleCreated) Material(); else Shape();
    }
    static void Set(IntPtr window, int attribute, int value)
    {
        try { DwmSetWindowAttribute(window, attribute, ref value, sizeof(int)); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

}
