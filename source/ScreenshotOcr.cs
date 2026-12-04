using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Shiyi;

internal static class ScreenshotOcr
{
    const string Install = "请在 Windows 设置 → 时间和语言 → 语言和区域 → 语言选项安装对应语言及基本键入。";

    public static async Task<(string Text, string Notice)> ReadAsync(Bitmap image, int direction, bool limitForTranslation = true)
    {
        direction = TranslationDirections.Normalize(direction);
        string? source = TranslationDirections.All[direction].Source;
        OcrEngine? chinese = direction == 0 || source == "zh-CN" ? FindEngine("zh-Hans", "zh-CN", "zh-SG") : null;
        OcrEngine? english = direction == 0 || source == "en" ? FindEngine("en-US", "en") : null;
        OcrEngine? engine = source switch
        {
            "ja" => FindEngine("ja-JP", "ja"),
            "ko" => FindEngine("ko-KR", "ko"),
            "en" => english,
            "zh-CN" => chinese,
            _ => chinese ?? english
        };
        string notice = "";
        if (engine == null)
        {
            engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null && OcrEngine.AvailableRecognizerLanguages.FirstOrDefault() is { } language)
                engine = OcrEngine.TryCreateFromLanguage(language);
            if (engine == null) throw new InvalidOperationException("Windows 未安装可用的 OCR 语言包。" + Install);
            if (source == null && direction != 0)
                notice = $"已使用 {engine.RecognizerLanguage.DisplayName} 进行 OCR。";
            else
            {
                string preferred = source switch { "en" => "英文", "zh-CN" => "简体中文", "ja" => "日文", "ko" => "韩文", _ => "中英" };
                notice = $"未安装{preferred} OCR 语言包，已改用 {engine.RecognizerLanguage.DisplayName}。{Install}";
            }
        }
        else if (direction == 0 && (chinese == null || english == null))
        {
            notice = $"未安装{(chinese == null ? "简体中文" : "英文")} OCR 语言包，已使用 {engine.RecognizerLanguage.DisplayName}。{Install}";
        }

        using var bitmap = ToSoftwareBitmap(image, (int)OcrEngine.MaxImageDimension);
        var result = await engine.RecognizeAsync(bitmap);
        if (direction == 0 && chinese != null && english != null && !IsMostlyChinese(result.Text))
        {
            var englishResult = await english.RecognizeAsync(bitmap);
            if (!string.IsNullOrWhiteSpace(englishResult.Text)) result = englishResult;
        }

        var (text, truncated) = MergeLines(result.Lines.Select(FormatLine), limitForTranslation);
        if (truncated) notice = ("原文已截断至 3000 字符。 " + notice).TrimEnd();
        return (text, notice);
    }

    internal static async Task<(string Message, bool Found)> CopyTextAsync(Bitmap image, int direction,
        Func<Bitmap, int, Task<(string Text, string Notice)>>? recognize = null, Func<string, Task>? copy = null)
    {
        recognize ??= (bitmap, mode) => ReadAsync(bitmap, mode, limitForTranslation: false);
        copy ??= value => ClipboardService.RetryAsync(() => Clipboard.SetText(value));
        var (text, notice) = await Task.Run(() => recognize(image, direction));
        if (string.IsNullOrWhiteSpace(text)) return (("截图中未识别到文字。 " + notice).TrimEnd(), false);
        await copy(text);
        int count = 0;
        foreach (var rune in text.EnumerateRunes())
            if (!Rune.IsWhiteSpace(rune)) count++;
        return (($"已识别并复制 {count} 字。 " + notice).TrimEnd(), true);
    }

    internal static string FormatLine(OcrLine line)
    {
        var words = line.Words;
        if (words.Count <= 1) return FixEmbeddedZero(line.Text);
        var sb = new StringBuilder();
        OcrWord? prev = null;
        foreach (var word in words)
        {
            string part = word.Text.Trim();
            if (part.Length == 0) continue;
            if (prev != null)
            {
                double gap = word.BoundingRect.X - (prev.BoundingRect.X + prev.BoundingRect.Width);
                double height = Math.Max(prev.BoundingRect.Height, word.BoundingRect.Height);
                bool prevAscii = IsAsciiWord(prev.Text);
                bool currAscii = IsAsciiWord(part);
                // zh-Hans OCR frequently splits Latin words into fragments with tiny kerning gaps (< 0.22 * height).
                bool isBogusSplit = prevAscii && currAscii && gap < height * 0.22;
                bool isPunct = part.Length == 1 && ",.!?;:)]}%".Contains(part[0]);
                bool prevCjk = IsUnspacedCjk(char.ConvertToUtf32(prev.Text, Math.Max(0, prev.Text.Length - (char.IsLowSurrogate(prev.Text[^1]) ? 2 : 1))));
                bool currCjk = IsUnspacedCjk(char.ConvertToUtf32(part, 0));
                if (!isBogusSplit && !isPunct && !(prevCjk && currCjk))
                    sb.Append(' ');
            }
            sb.Append(part);
            prev = word;
        }
        return FixEmbeddedZero(sb.ToString());
    }

    static bool IsAsciiWord(string s)
    {
        foreach (char c in s)
            if (c is not ((>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '\'' or '-' or '0')) return false;
        return s.Length > 0;
    }

    static string FixEmbeddedZero(string s)
    {
        if (!s.Contains('0')) return s;
        var chars = s.ToCharArray();
        for (int i = 1; i < chars.Length - 1; i++)
        {
            if (chars[i] == '0' && char.IsAsciiLetter(chars[i - 1]) && char.IsAsciiLetter(chars[i + 1]))
                chars[i] = 'o';
        }
        return new string(chars);
    }

    static OcrEngine? FindEngine(params string[] preferences)
    {
        foreach (string tag in preferences)
        {
            var match = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(language =>
                language.LanguageTag.Equals(tag, StringComparison.OrdinalIgnoreCase)
                || language.LanguageTag.StartsWith(tag + "-", StringComparison.OrdinalIgnoreCase));
            if (match != null && OcrEngine.TryCreateFromLanguage(match) is { } engine) return engine;
        }
        return null;
    }

    static bool IsMostlyChinese(string text)
    {
        int zh = 0, total = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune)) continue;
            total++;
            if (rune.Value is >= 0x3400 and <= 0x9fff or >= 0x20000 and <= 0x323af) zh++;
        }
        return total > 0 && zh * 4 >= total;
    }

    static SoftwareBitmap ToSoftwareBitmap(Bitmap image, int limit)
    {
        const int pad = 24;
        int maxContent = Math.Max(1, limit - pad * 2);
        double desired = Math.Min(image.Width, image.Height) < 160 ? 3.0 : 2.0;
        double scale = Math.Min(desired, (double)maxContent / Math.Max(image.Width, image.Height));
        int contentWidth = Math.Max(1, (int)Math.Round(image.Width * scale));
        int contentHeight = Math.Max(1, (int)Math.Round(image.Height * scale));
        int width = contentWidth + pad * 2, height = contentHeight + pad * 2;

        Color edge = image.Width > 0 && image.Height > 0 ? Color.FromArgb(255, image.GetPixel(0, 0)) : Color.White;
        using var pixels = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(pixels))
        {
            graphics.Clear(edge);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(image, new Rectangle(pad, pad, contentWidth, contentHeight), new Rectangle(0, 0, image.Width, image.Height), GraphicsUnit.Pixel);
        }

        int rowBytes = width * 4;
        byte[] bytes = new byte[rowBytes * height];
        var data = pixels.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * rowBytes, rowBytes);
        }
        finally { pixels.UnlockBits(data); }
        using var writer = new DataWriter();
        writer.WriteBytes(bytes);
        return SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
    }

    public static (string Text, bool Truncated) MergeLines(IEnumerable<string> lines, bool limitForTranslation = true)
    {
        var text = new StringBuilder();
        int last = 0;
        foreach (string raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (text.Length > 0)
            {
                int first = Rune.TryGetRuneAt(line, 0, out var rune) ? rune.Value : line[0];
                if (last == '\u00AD') text.Length--;
                else if (!IsUnspacedCjk(last) && !IsUnspacedCjk(first) && !(last == '-' && char.IsLetter(line[0]))
                    && !",.!?;:)]}%".Contains(line[0]))
                    text.Append(' ');
            }
            bool gap = false;
            foreach (var rune in line.EnumerateRunes())
            {
                if (Rune.IsWhiteSpace(rune)) { gap = true; continue; }
                if (gap && !(IsUnspacedCjk(last) && IsUnspacedCjk(rune.Value))) text.Append(' ');
                text.Append(rune);
                last = rune.Value;
                gap = false;
            }
        }
        if (!limitForTranslation || text.Length <= TranslationService.MaxTextLength) return (text.ToString(), false);
        int length = TranslationService.MaxTextLength;
        if (char.IsSurrogatePair(text[length - 1], text[length])) length--;
        return (text.ToString(0, length).TrimEnd(), true);
    }

    static bool IsUnspacedCjk(int value) => value is >= 0x2e80 and <= 0x2fdf or >= 0x3000 and <= 0x303f
        or >= 0x3400 and <= 0x9fff or >= 0xf900 and <= 0xfaff or >= 0xff01 and <= 0xff60
        or >= 0x20000 and <= 0x323af or >= 0x3040 and <= 0x30ff or >= 0x31f0 and <= 0x31ff or >= 0xff66 and <= 0xff9f;
}
