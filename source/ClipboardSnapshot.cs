using System.Runtime.InteropServices;
using System.Text;

namespace Shiyi;

// Keep native, independently owned data, never an IDataObject from another process.
// Re-publishing arbitrary IDataObject formats through OleFlushClipboard can crash
// inside ole32.dll (0xc0000005), beyond the reach of managed exception handlers.
internal sealed class ClipboardSnapshot : IDisposable
{
    readonly List<ClipboardData> formats = new();
    bool disposed;
    public uint Sequence { get; private set; }

    public static ClipboardSnapshot Capture()
    {
        Open(IntPtr.Zero);
        var snapshot = new ClipboardSnapshot();
        var unavailable = new List<uint>();
        try
        {
            uint format = 0;
            while (true)
            {
                Marshal.SetLastPInvokeError(0);
                format = EnumClipboardFormats(format);
                if (format == 0)
                {
                    if (Marshal.GetLastPInvokeError() != 0) throw Unavailable();
                    break;
                }
                // These formats refer to the old owner/process, not portable data.
                if (IsOleBookkeeping(format)) continue;
                // These require the original application's lifetime/cleanup protocol.
                // Refuse the operation before Ctrl+C rather than lose that content.
                if (format == 0x80 || format is >= 0x200 and <= 0x3ff)
                    throw new InvalidOperationException("当前剪贴板含有应用专用数据，请手动粘贴需要翻译的文字。");
                IntPtr data = GetClipboardData(format); // Also materializes delayed formats.
                if (data == IntPtr.Zero) { unavailable.Add(format); continue; }
                snapshot.formats.Add(ClipboardData.Duplicate(format, data));
            }
            // Windows can enumerate synthesized text/image formats even when that
            // conversion is unavailable (for example through remote clipboard sync).
            // Preserve their available source representation instead; never ignore
            // an unavailable application format with no equivalent representation.
            foreach (uint missing in unavailable)
                if (!snapshot.formats.Any(data => Equivalent(missing, data.Format))) throw Unavailable();
            snapshot.Sequence = Native.GetClipboardSequenceNumber();
            return snapshot;
        }
        catch { snapshot.Dispose(); throw; }
        finally { CloseClipboard(); }
    }

    static bool Equivalent(uint left, uint right) =>
        (left is 1 or 7 or 13 && right is 1 or 7 or 13)
        || (left is 2 or 8 or 17 && right is 2 or 8 or 17)
        || (left is 3 or 14 && right is 3 or 14);

    // Compare and replace while holding the clipboard lock: a user copy that wins
    // the race must never be overwritten, including during a retry after contention.
    public bool Restore(uint? expectedSequence = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        using var window = new ClipboardWindow();
        Open(window.Handle);
        var copies = new List<ClipboardData>();
        try
        {
            if (expectedSequence.HasValue && Native.GetClipboardSequenceNumber() != expectedSequence.Value) return false;
            // Allocate everything before changing the clipboard. Retain the snapshot
            // so it can be restored again and released deterministically afterwards.
            foreach (var data in formats) copies.Add(ClipboardData.Duplicate(data.Format, data.DangerousGetHandle()));
            if (!EmptyClipboard()) throw Unavailable();
            foreach (var data in copies)
            {
                if (SetClipboardData(data.Format, data.DangerousGetHandle()) == IntPtr.Zero) throw Unavailable();
                data.SetHandleAsInvalid(); // Windows owns successfully published handles.
            }
            return true;
        }
        finally
        {
            foreach (var data in copies) data.Dispose();
            CloseClipboard();
        }
    }

    public static string ReadText(uint expectedSequence, out uint sequence, uint expectedOwnerProcess = 0)
    {
        Open(IntPtr.Zero);
        try
        {
            if (Native.GetClipboardSequenceNumber() != expectedSequence)
                throw new InvalidOperationException("剪贴板已被其他操作更新，请重新选中文字。");
            if (expectedOwnerProcess != 0)
            {
                Native.GetWindowThreadProcessId(Native.GetClipboardOwner(), out uint ownerProcess);
                if (ownerProcess != expectedOwnerProcess)
                    throw new InvalidOperationException("剪贴板已被其他操作更新，请重新选中文字。");
            }
            string text = "";
            if (IsClipboardFormatAvailable(13))
            {
                IntPtr data = GetClipboardData(13);
                if (data == IntPtr.Zero) throw Unavailable();
                ulong bytes = GlobalSize(data).ToUInt64();
                if (bytes == 0 || bytes > int.MaxValue) throw Unavailable();
                IntPtr pointer = GlobalLock(data);
                if (pointer == IntPtr.Zero) throw Unavailable();
                try
                {
                    text = Marshal.PtrToStringUni(pointer, (int)(bytes / 2)) ?? "";
                    int end = text.IndexOf('\0');
                    if (end >= 0) text = text[..end];
                }
                finally { GlobalUnlock(data); }
            }
            // Delayed rendering can advance the sequence while GetClipboardData
            // runs. Other writers cannot modify the clipboard while we hold it.
            sequence = Native.GetClipboardSequenceNumber();
            return text;
        }
        finally { CloseClipboard(); }
    }

    static bool IsOleBookkeeping(uint format)
    {
        if (format < 0xc000) return false;
        var name = new StringBuilder(256);
        GetClipboardFormatName(format, name, name.Capacity);
        return name.ToString() is "DataObject" or "Ole Private Data" or "Ole Clipboard Persist On Flush"
            or "DataObjectAttributes" or "DataObjectAttributesRequiringElevation";
    }

    static void Open(IntPtr window) { if (!OpenClipboard(window)) throw Unavailable(); }
    static ExternalException Unavailable() => new("剪贴板暂时不可用，请稍后重试。");
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var data in formats) data.Dispose();
        formats.Clear();
    }

    sealed class ClipboardWindow : NativeWindow, IDisposable
    {
        public ClipboardWindow() => CreateHandle(new CreateParams { Caption = "Shiyi.Clipboard", Parent = new IntPtr(-3) });
        public void Dispose() => DestroyHandle();
    }

    sealed class ClipboardData : SafeHandle
    {
        public uint Format { get; }
        uint StorageFormat => Format switch { 0x82 => 2, 0x83 => 3, 0x8e => 14, _ => Format };
        ClipboardData(uint format, IntPtr data) : base(IntPtr.Zero, true) { Format = format; SetHandle(data); }
        public override bool IsInvalid => handle == IntPtr.Zero;
        public static ClipboardData Duplicate(uint format, IntPtr source)
        {
            uint storage = format switch { 0x82 => 2, 0x83 => 3, 0x8e => 14, _ => format };
            // OleDuplicateData only copies storage; it never publishes/flushes an
            // IDataObject. Enhanced metafiles need their own GDI duplication API.
            IntPtr copy = storage == 14 ? CopyEnhMetaFile(source, null) : OleDuplicateData(source, (ushort)storage, 2);
            if (copy == IntPtr.Zero) throw Unavailable();
            return new ClipboardData(format, copy);
        }
        protected override bool ReleaseHandle()
        {
            switch (StorageFormat)
            {
                case 2: case 9: return DeleteObject(handle);
                case 14: return DeleteEnhMetaFile(handle);
                case 3:
                    IntPtr pointer = GlobalLock(handle);
                    if (pointer != IntPtr.Zero)
                    {
                        var picture = Marshal.PtrToStructure<MetafilePicture>(pointer);
                        if (picture.Metafile != IntPtr.Zero) DeleteMetaFile(picture.Metafile);
                        GlobalUnlock(handle);
                    }
                    break;
            }
            return GlobalFree(handle) == IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct MetafilePicture { public int MappingMode, Width, Height; public IntPtr Metafile; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClipboardFormatName(uint format, StringBuilder name, int count);
    [DllImport("kernel32.dll", SetLastError = true)] static extern UIntPtr GlobalSize(IntPtr data);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr data);
    [DllImport("ole32.dll", SetLastError = true)] static extern IntPtr OleDuplicateData(IntPtr source, ushort format, uint flags);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CopyEnhMetaFile(IntPtr source, string? file);
    [DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr data);
    [DllImport("gdi32.dll")] static extern bool DeleteMetaFile(IntPtr data);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr data);
}
