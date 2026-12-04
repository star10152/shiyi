using System.Runtime.InteropServices;

namespace Shiyi;

internal sealed class DoubleCopyGesture
{
    public const uint IntervalMilliseconds = 500;
    bool held;
    (uint Time, IntPtr Window, uint Sequence)? first;

    public uint? CopyKey(bool down, bool ctrlOnly, uint time, IntPtr window, uint sequence)
    {
        if (!down) { held = false; return null; }
        if (held) return null;
        held = true;
        if (!ctrlOnly || window == IntPtr.Zero) { Reset(); return null; }
        if (first is { } previous && previous.Window == window && unchecked(time - previous.Time) <= IntervalMilliseconds)
        {
            Reset();
            return previous.Sequence;
        }
        first = (time, window, sequence);
        return null;
    }

    public void Reset() => first = null;
}

internal sealed class QuickCopyMonitor : IDisposable
{
    const int KeyboardHook = 13, MouseHook = 14;
    const uint Injected = 0x10;
    delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    readonly HookProc keyboardCallback, mouseCallback;
    readonly DoubleCopyGesture gesture = new();
    readonly IntPtr keyboardHook, mouseHook;
    bool enabled;
    public bool KeyboardAvailable => keyboardHook != IntPtr.Zero;
    public bool Enabled
    {
        get => enabled && KeyboardAvailable;
        set { enabled = value; gesture.Reset(); }
    }

    public event Action<Point, IntPtr, uint>? DoubleCopied;
    public event Action<Point>? MousePressed;

    public QuickCopyMonitor()
    {
        keyboardCallback = OnKeyboard;
        mouseCallback = OnMouse;
        var module = GetModuleHandle(null);
        keyboardHook = SetWindowsHookEx(KeyboardHook, keyboardCallback, module, 0);
        mouseHook = SetWindowsHookEx(MouseHook, mouseCallback, module, 0);
    }

    IntPtr OnKeyboard(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && (int)message is 0x100 or 0x101 or 0x104 or 0x105)
        {
            var key = Marshal.PtrToStructure<KeyboardData>(data);
            if ((key.Flags & Injected) == 0)
            {
                bool down = (int)message is 0x100 or 0x104;
                if (key.VirtualKey == (int)Keys.C)
                {
                    bool copy = down && Enabled && KeyDown(0x11) && !KeyDown(0x10) && !KeyDown(0x12) && !KeyDown(0x5b) && !KeyDown(0x5c);
                    var window = copy ? Native.GetForegroundWindow() : IntPtr.Zero;
                    uint sequence = copy ? Native.GetClipboardSequenceNumber() : 0;
                    if (gesture.CopyKey(down, copy, key.Time, window, sequence) is uint previous)
                        DoubleCopied?.Invoke(Native.CursorPoint(), window, previous);
                }
                else if (down && key.VirtualKey is not (0x11 or 0xa2 or 0xa3))
                    gesture.Reset();
            }
        }
        return CallNextHookEx(keyboardHook, code, message, data);
    }

    IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && (int)message == 0x0201)
        {
            gesture.Reset();
            var point = Marshal.PtrToStructure<Native.POINT>(data);
            MousePressed?.Invoke(new Point(point.X, point.Y));
        }
        return CallNextHookEx(mouseHook, code, message, data);
    }

    static bool KeyDown(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(keyboardHook);
        if (mouseHook != IntPtr.Zero) UnhookWindowsHookEx(mouseHook);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyboardData { public uint VirtualKey, ScanCode, Flags, Time; public UIntPtr Extra; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
}
