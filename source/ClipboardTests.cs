using System.Collections.Specialized;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Shiyi;

internal static class ClipboardTests
{
    const string Sentinel = "拾译剪贴板回归测试 😀𠀀\r\n第二行";
    static void Check(bool condition) { if (!condition) throw new InvalidOperationException("剪贴板数据或资源检查失败"); }
    internal static T Retry<T>(Func<T> action)
    {
        for (int i = 0; ; i++)
        {
            try { return action(); }
            catch (ExternalException) when (i < 20)
            {
                if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) Application.DoEvents();
                Thread.Sleep(20);
            }
        }
    }
    static ClipboardSnapshot Snapshot() => Retry(ClipboardService.Snapshot);
    static bool Restore(ClipboardSnapshot snapshot, uint? expected = null) => Retry(() => snapshot.Restore(expected));
    internal static void Retry(Action action) => Retry(() => { action(); return true; });

    public static void Register(Action<string, Action> test)
    {
        void Test(string name, Action action) => test(name, () =>
        {
            using var original = Snapshot();
            try { action(); }
            finally { Restore(original); }
        });
        void RoundTrip(Action populate, Action verify)
        {
            populate();
            using (var snapshot = Snapshot())
            {
                Retry(() => Clipboard.SetText("临时取词内容"));
                Check(Restore(snapshot));
                Retry(verify);
            }
            Retry(verify); // Publishing transfers copies, never the snapshot's own handles.
        }
        Test("双击 Ctrl+C 读取新复制的纯文本，剪贴板内容与序列不变", () =>
        {
            uint before = Native.GetClipboardSequenceNumber();
            Retry(() => Clipboard.SetText("双击复制 UTF-8 test"));
            uint copied = Native.GetClipboardSequenceNumber();
            var target = Native.GetForegroundWindow();
            var read = Task.Run(() => ClipboardService.ReadCopiedTextAsync(target, before, () => true));
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (!read.IsCompleted && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Check(read.IsCompletedSuccessfully && read.Result == "双击复制 UTF-8 test");
            Check(copied == Native.GetClipboardSequenceNumber() && Retry(() => Clipboard.GetText()) == read.Result);
        });
        Test("原生恢复 Unicode 文本，释放快照和窗口后仍可粘贴", () =>
            RoundTrip(() => Retry(() => Clipboard.SetText(Sentinel)), () => Check(Clipboard.GetText() == Sentinel)));
        Test("原生恢复空剪贴板", () => RoundTrip(() => Retry(Clipboard.Clear), () => Check(Clipboard.GetDataObject()?.GetFormats().Length is null or 0)));
        Test("原生恢复 HTML、RTF 与纯文本多格式", () =>
        {
            const string html = "<html><body><b>Shiyi</b></body></html>";
            const string rtf = "{\\rtf1\\ansi Shiyi}";
            RoundTrip(() =>
            {
                var data = new DataObject(); data.SetText(Sentinel, TextDataFormat.UnicodeText);
                data.SetText(html, TextDataFormat.Html); data.SetText(rtf, TextDataFormat.Rtf);
                Retry(() => Clipboard.SetDataObject(data, false)); // Exercise delayed OLE data from a producer.
            }, () => Check(Clipboard.GetText() == Sentinel && Clipboard.GetText(TextDataFormat.Html) == html && Clipboard.GetText(TextDataFormat.Rtf) == rtf));
        });
        Test("原生恢复位图及 DIB，像素和尺寸保持一致", () =>
        {
            using var bitmap = new Bitmap(41, 37);
            bitmap.SetPixel(17, 11, Color.Red);
            RoundTrip(() => Retry(() => Clipboard.SetImage(bitmap)), () =>
            {
                using var image = Clipboard.GetImage();
                Check(image is Bitmap restored && restored.Size == bitmap.Size && restored.GetPixel(17, 11).ToArgb() == Color.Red.ToArgb());
            });
        });
        Test("原生恢复文件列表与剪切标记", () =>
        {
            string[] paths = { Path.Combine(Path.GetTempPath(), "拾译 文件一.txt"), Path.Combine(Path.GetTempPath(), "file-two.png") };
            RoundTrip(() =>
            {
                var data = new DataObject(); var files = new StringCollection(); files.AddRange(paths);
                data.SetFileDropList(files); data.SetData("Preferred DropEffect", false, new MemoryStream(new byte[] { 2, 0, 0, 0 }));
                Retry(() => Clipboard.SetDataObject(data, false));
            }, () =>
            {
                Check(Clipboard.GetFileDropList().Cast<string>().SequenceEqual(paths));
                using var stream = Clipboard.GetData("Preferred DropEffect") as MemoryStream;
                Check(stream != null && stream.ToArray().SequenceEqual(new byte[] { 2, 0, 0, 0 }));
            });
        });
        Test("原生恢复自定义二进制格式，无 OLE 对象再封装", () =>
        {
            byte[] bytes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            RoundTrip(() =>
            {
                var data = new DataObject(); data.SetText(Sentinel);
                data.SetData("Shiyi.Clipboard.Regression", false, new MemoryStream(bytes));
                Retry(() => Clipboard.SetDataObject(data, false));
            }, () =>
            {
                using var stream = Clipboard.GetData("Shiyi.Clipboard.Regression") as MemoryStream;
                Check(stream != null && stream.ToArray().SequenceEqual(bytes));
            });
        });
        Test("用户新复制的内容不会被快照覆盖", () =>
        {
            Retry(() => Clipboard.SetText(Sentinel)); using var snapshot = Snapshot();
            Retry(() => Clipboard.SetText("已复制的选中文字")); uint copied = Native.GetClipboardSequenceNumber();
            Retry(() => Clipboard.SetText("用户刚复制的新内容"));
            Check(!Restore(snapshot, copied) && Retry(() => Clipboard.GetText()) == "用户刚复制的新内容");
        });
        Test("剪贴板忙时拒绝写入，重试仍检查用户更新", () =>
        {
            Retry(() => Clipboard.SetText(Sentinel)); using var snapshot = Snapshot();
            Retry(() => Clipboard.SetText("临时选中文字")); uint copied = Native.GetClipboardSequenceNumber();
            using var ready = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            var holder = Task.Run(() =>
            {
                Retry(() => { if (!OpenClipboard(IntPtr.Zero)) throw new ExternalException("无法锁定剪贴板"); return true; });
                try { ready.Set(); release.Wait(); }
                finally { CloseClipboard(); }
            });
            try
            {
                if (!ready.Wait(TimeSpan.FromSeconds(3))) throw new InvalidOperationException("测试线程未及时锁定剪贴板。");
                bool rejected = false;
                try { snapshot.Restore(copied); } catch (ExternalException) { rejected = true; }
                if (!rejected) throw new InvalidOperationException("锁定期间恢复剪贴板应返回忙碌错误。");
            }
            finally { release.Set(); holder.GetAwaiter().GetResult(); }
            const string updated = "锁释放后用户复制的新内容";
            Retry(() => Clipboard.SetText(updated));
            if (Restore(snapshot, copied)) throw new InvalidOperationException("重试时覆盖了用户新复制的内容。");
            Check(Retry(() => Clipboard.GetText()) == updated);
        });
        Test("跨进程复制来源检查，拒绝把用户复制当作选区", () =>
        {
            Retry(() => Clipboard.SetText("用户的新复制")); bool rejected = false;
            uint sequence = Native.GetClipboardSequenceNumber();
            try { Retry(() => ClipboardSnapshot.ReadText(sequence, out _, uint.MaxValue)); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && Native.GetClipboardSequenceNumber() == sequence);
        });
        Test("连续 500 次图文快照恢复，无 GDI 句柄持续增长", () =>
        {
            using var bitmap = new Bitmap(41, 37); bitmap.SetPixel(17, 11, Color.Blue);
            Retry(() => Clipboard.SetImage(bitmap));
            using var image = Snapshot();
            Retry(() => Clipboard.SetText("临时选区"));
            using var temporary = Snapshot();
            Restore(image);
            uint before = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            for (int i = 0; i < 500; i++)
            {
                using var snapshot = Snapshot();
                Restore(temporary);
                Check(Restore(snapshot));
                Application.DoEvents();
                Thread.Sleep(10);
            }
            using var restored = Retry(() => Clipboard.GetImage() as Bitmap);
            if (restored?.GetPixel(17, 11).ToArgb() != Color.Blue.ToArgb())
                throw new InvalidOperationException("压力测试后剪贴板位图的验证像素不匹配。");
            uint after = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            if (after > before + 4) throw new InvalidOperationException($"GDI 句柄从 {before} 增至 {after}。");
        });
    }

    public static int Run(string path)
    {
        var lines = new List<string>(); int failed = 0;
        Register((name, action) =>
        {
            try { action(); lines.Add("PASS  " + name); }
            catch (Exception e) { lines.Add("FAIL  " + name + " : " + e); failed++; }
        });
        lines.Add($"\n结果：{lines.Count(line => line.StartsWith("PASS"))} 项通过，{failed} 项失败。未调用翻译 API，测试后恢复原剪贴板。");
        File.WriteAllLines(Path.GetFullPath(path), lines, new UTF8Encoding(false));
        return failed == 0 ? 0 : 1;
    }

    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint flags);
}
