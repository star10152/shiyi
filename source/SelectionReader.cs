using System.Windows.Automation;

namespace Shiyi;

internal static class SelectionReader
{
    static int reading;
    public static async Task<(string? Text, bool Protected)> ReadAsync(IntPtr foreground)
    {
        // UI Automation calls can block inside another process. Allow only one worker at a time.
        if (Interlocked.Exchange(ref reading, 1) != 0) return default;
        var read = Task.Run<(string?, bool)>(() =>
        {
            try
            {
                if (foreground == IntPtr.Zero || Native.GetForegroundWindow() != foreground) return default;
                var element = AutomationElement.FocusedElement;
                if (element?.Current.IsPassword == true) return (null, true);
                for (int depth = 0; element != null && depth < 6; depth++)
                {
                    if (element.Current.ProcessId != (int)Environment.ProcessId &&
                        element.TryGetCurrentPattern(TextPattern.Pattern, out object pattern))
                    {
                        var ranges = ((TextPattern)pattern).GetSelection();
                        var text = string.Join("\n", ranges.Select(range => range.GetText(3001)));
                        if (!string.IsNullOrWhiteSpace(text)) return (text.Trim(), false);
                    }
                    element = TreeWalker.ControlViewWalker.GetParent(element);
                }
                // PDF readers often focus a viewport pane while exposing text on a child document.
                var window = AutomationElement.FromHandle(foreground);
                var document = window.FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
                    new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true)));
                if (document != null && document.TryGetCurrentPattern(TextPattern.Pattern, out object documentPattern))
                {
                    string selected = string.Join("\n", ((TextPattern)documentPattern).GetSelection().Select(range => range.GetText(3001)));
                    if (!string.IsNullOrWhiteSpace(selected)) return (selected.Trim(), false);
                }
                return default;
            }
            catch (Exception) { return default; }
            finally { Interlocked.Exchange(ref reading, 0); }
        });
        return await Task.WhenAny(read, Task.Delay(1400)) == read ? await read : default;
    }
}
