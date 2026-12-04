using System.Runtime.InteropServices;

namespace Shiyi;

internal static class WindowTransition
{
    static readonly HashSet<Form> changing = new();
    public static void Run(Form form, Action change)
    {
        if (!changing.Add(form)) { change(); return; }
        form.SuspendLayout();
        try
        {
            change();
        }
        finally
        {
            try
            {
                if (!form.IsDisposed) form.ResumeLayout(true);
            }
            finally
            {
                changing.Remove(form);
                if (!form.IsDisposed && form.IsHandleCreated && form.Visible && form.WindowState != FormWindowState.Minimized) Refresh(form);
            }
        }
    }
    public static void Refresh(Form form) => RedrawWindow(form.Handle, IntPtr.Zero, IntPtr.Zero, 0x485);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr window, IntPtr rectangle, IntPtr region, uint flags);
}
