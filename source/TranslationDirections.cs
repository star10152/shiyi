using System.Text;
using System.Runtime.InteropServices;

namespace Shiyi;

internal static class TranslationDirections
{
    internal sealed record Direction(string Label, string? Source, string? Target);
    public static readonly IReadOnlyList<Direction> All = new[]
    {
        new Direction("自动检测 ⇄ 中英", null, null),
        new Direction("英文 → 简体中文", "en", "zh-CN"),
        new Direction("简体中文 → 英文", "zh-CN", "en"),
        new Direction("任意语言 → 简体中文", null, "zh-CN"),
        new Direction("简体中文 → 日文", "zh-CN", "ja"),
        new Direction("简体中文 → 韩文", "zh-CN", "ko"),
        new Direction("日文 → 简体中文", "ja", "zh-CN"),
        new Direction("韩文 → 简体中文", "ko", "zh-CN")
    };

    public static int Normalize(int index) => index >= 0 && index < All.Count ? index : 0;

    public static string PairFor(string text, int mode)
    {
        var direction = All[Normalize(mode)];
        if (direction.Target == null)
            return TranslationService.ContainsChinese(text) ? "zh-CN|en" : "en|zh-CN";
        return (direction.Source ?? "auto") + "|" + direction.Target;
    }

    public static string FreePair(string text, string pair)
    {
        if (pair != "auto|zh-CN") return pair;
        string language = TextLanguage.Detect(text);
        return (language switch { "zh-Hans" => "zh-CN", "zh-Hant" => "zh-TW", _ => language }) + "|zh-CN";
    }

    public static string Target(string pair) => pair[(pair.IndexOf('|') + 1)..];
    public static string TargetName(string pair) => Target(pair) switch
    {
        "en" => "English",
        "ja" => "Japanese",
        "ko" => "Korean",
        _ => "Simplified Chinese"
    };
}

internal static class TextLanguage
{
    public static string Detect(string text)
    {
        string? script = ScriptLanguage(text);
        return script ?? DetectWithWindows(text) ?? (TranslationService.ContainsChinese(text) ? "zh-Hans" : "en");
    }

    public static string SpeechLanguage(string text, string? expected = null)
    {
        if (ScriptLanguage(text) is { } script) return script;
        if (TranslationService.ContainsChinese(text))
        {
            if (expected == "ja") return "ja"; // Japanese can consist entirely of kanji.
            return DetectWithWindows(text) == "zh-Hant" ? "zh-Hant" : "zh-Hans";
        }
        if (text.Any(char.IsAsciiLetter)) return "en";
        return expected ?? "en";
    }

    static string? ScriptLanguage(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value is >= 0x3041 and <= 0x30ff or >= 0x31f0 and <= 0x31ff or >= 0xff66 and <= 0xff9f) return "ja";
            if (rune.Value is >= 0x1100 and <= 0x11ff or >= 0x3131 and <= 0x318e or >= 0xac00 and <= 0xd7ff) return "ko";
        }
        return null;
    }

    static string? DetectWithWindows(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // ELS returns a relevancy-ordered UTF-16 list. Keep the source pinned until the property bag is freed.
        var serviceId = GCHandle.Alloc(new Guid("CF7E00B1-909B-4D95-A8F4-611F7C377702"), GCHandleType.Pinned);
        try
        {
            var options = new MappingEnumOptions { Size = (nuint)Marshal.SizeOf<MappingEnumOptions>(), Guid = serviceId.AddrOfPinnedObject() };
            if (MappingGetServices(ref options, out IntPtr services, out uint count) < 0 || services == IntPtr.Zero) return null;
            try
            {
                if (count == 0) return null;
                string normalized = text.Normalize();
                var pinnedText = GCHandle.Alloc(normalized, GCHandleType.Pinned);
                try
                {
                    var properties = new MappingPropertyBag { Size = (nuint)Marshal.SizeOf<MappingPropertyBag>() };
                    if (MappingRecognizeText(services, pinnedText.AddrOfPinnedObject(), (uint)normalized.Length, 0, IntPtr.Zero, ref properties) != 0)
                        return null;
                    try
                    {
                        if (properties.RangeCount == 0 || properties.Ranges == IntPtr.Zero) return null;
                        var result = Marshal.PtrToStructure<MappingRange>(properties.Ranges);
                        if (result.Data == IntPtr.Zero || result.Bytes < 2) return null;
                        string? tag = Marshal.PtrToStringUni(result.Data, (int)(result.Bytes / 2))?.Split('\0')[0];
                        return string.IsNullOrWhiteSpace(tag) || tag == "und" ? null : tag;
                    }
                    finally { MappingFreePropertyBag(ref properties); }
                }
                finally { pinnedText.Free(); }
            }
            finally { MappingFreeServices(services); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or ArgumentException) { return null; }
        finally { serviceId.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MappingEnumOptions
    {
        public nuint Size;
        public IntPtr Category, InputLanguage, OutputLanguage, InputScript, OutputScript, InputContentType, OutputContentType, Guid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MappingPropertyBag
    {
        public nuint Size;
        public IntPtr Ranges;
        public uint RangeCount;
        public IntPtr ServiceData;
        public uint ServiceSize;
        public IntPtr CallerData;
        public uint CallerSize;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MappingRange
    {
        public uint Start, End;
        public IntPtr Description;
        public uint DescriptionLength;
        public IntPtr Data;
        public uint Bytes;
    }

    [DllImport("elscore.dll")] static extern int MappingGetServices(ref MappingEnumOptions options, out IntPtr services, out uint count);
    [DllImport("elscore.dll")] static extern int MappingRecognizeText(IntPtr service, IntPtr text, uint length, uint start, IntPtr options, ref MappingPropertyBag result);
    [DllImport("elscore.dll")] static extern int MappingFreePropertyBag(ref MappingPropertyBag result);
    [DllImport("elscore.dll")] static extern int MappingFreeServices(IntPtr services);
}
