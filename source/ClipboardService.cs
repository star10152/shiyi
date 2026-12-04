using System.Runtime.InteropServices;

namespace Shiyi;

internal static class ClipboardService
{
    public static async Task RetryAsync(Action action)
    {
        for (int i = 0; ; i++)
        {
            try { action(); return; }
            catch (ExternalException) when (i < 7) { await Task.Delay(45); }
        }
    }

    public static ClipboardSnapshot Snapshot() => ClipboardSnapshot.Capture();

    public static async Task<string> ReadCopiedTextAsync(IntPtr target, uint before, Func<bool> isCurrent)
    {
        await Task.Delay(80);
        for (int attempt = 0; ; attempt++)
        {
            if (!isCurrent() || Native.GetForegroundWindow() != target) return "";
            uint sequence = Native.GetClipboardSequenceNumber();
            if (sequence != before)
            {
                try { return ClipboardSnapshot.ReadText(sequence, out _).Trim(); }
                catch (ExternalException) when (attempt < 5) { }
            }
            if (attempt == 5) return "";
            await Task.Delay(35);
        }
    }

    public static async Task<string> ReadSelectionAsync(Keys triggerKey = Keys.Q, IntPtr expectedTarget = default)
    {
        var target = Native.GetForegroundWindow();
        if (expectedTarget != IntPtr.Zero && target != expectedTarget) throw new InvalidOperationException("当前窗口已切换，请重新选中文字。");
        // Let the hotkey modifiers go before sending Ctrl+C to the original app.
        for (int i = 0; i < 150; i++)
        {
            if (new[] { 0x10, 0x11, 0x12, (int)triggerKey }.All(k => (Native.GetAsyncKeyState(k) & 0x8000) == 0)) break;
            if (i == 149) throw new InvalidOperationException("请松开快捷键后再试。");
            await Task.Delay(10);
        }
        if (target != Native.GetForegroundWindow()) throw new InvalidOperationException("当前窗口已切换，请重新选中文字。");
        Native.GetWindowThreadProcessId(target, out var process);
        if (process == Environment.ProcessId) throw new InvalidOperationException("在输入框中直接输入，然后点击“翻译”。");
        ClipboardSnapshot? snapshot = null;
        await RetryAsync(() => snapshot = Snapshot());
        using var original = snapshot!;
        uint before = original.Sequence;
        uint copied = before;
        try
        {
            if (target != Native.GetForegroundWindow()) throw new InvalidOperationException("当前窗口已切换，请重新选中文字。");
            if (Native.GetClipboardSequenceNumber() != before) throw new InvalidOperationException("剪贴板已被其他操作更新，请重新选中文字。");
            Native.CopySelection();
            uint observed = before;
            for (int i = 0; i < 80; i++)
            {
                await Task.Delay(25);
                observed = Native.GetClipboardSequenceNumber();
                if (observed != before) break;
            }
            if (observed == before) throw new InvalidOperationException("未读取到选中文字。请在支持复制的窗口中划选后重试，或手动粘贴。");
            string text = "";
            await RetryAsync(() =>
            {
                text = ClipboardSnapshot.ReadText(observed, out copied, process);
            });
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("选中的内容不是可复制的文字。");
            return text.Trim();
        }
        finally
        {
            // Never overwrite clipboard contents changed by the user while waiting.
            if (copied != before)
                await RetryAsync(() => original.Restore(copied));
        }
    }
}
