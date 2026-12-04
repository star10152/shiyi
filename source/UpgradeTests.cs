using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Shiyi;

internal static class UpgradeTests
{
    static void Check(bool condition) { if (!condition) throw new InvalidOperationException("断言失败"); }

    public static void Register(Action<string, Action> test)
    {
        test("八种翻译方向兼容旧索引，日语和韩语提示词及 MyMemory 语言对正确", () =>
        {
            string[] expected = { "en|zh-CN", "en|zh-CN", "zh-CN|en", "auto|zh-CN", "zh-CN|ja", "zh-CN|ko", "ja|zh-CN", "ko|zh-CN" };
            Check(TranslationDirections.All.Count == expected.Length);
            for (int i = 0; i < expected.Length; i++) Check(TranslationService.PairFor("English text", i) == expected[i]);
            Check(TranslationDirections.Normalize(9) == 0 && TranslationService.PairFor("中文", 0) == "zh-CN|en");
            Check(TranslationService.SystemPrompt(expected[4], null).Contains("Japanese") && TranslationService.SystemPrompt(expected[5], null).Contains("Korean"));
            Check(TranslationDirections.FreePair("こんにちは", expected[3]) == "ja|zh-CN");
            Check(TranslationDirections.FreePair("한국어", expected[3]) == "ko|zh-CN");
            Check(TranslationDirections.FreePair("Bonjour, je voudrais vous remercier pour votre aide.", expected[3]) == "fr|zh-CN");
        });

        test("双击 Ctrl+C 要求两次按下，区分自动重复、超时、窗口切换及非复制键", () =>
        {
            var gesture = new DoubleCopyGesture();
            var first = new IntPtr(1);
            var second = new IntPtr(2);
            Check(gesture.CopyKey(true, true, 10, first, 10) == null);
            Check(gesture.CopyKey(true, true, 200, first, 20) == null);
            gesture.CopyKey(false, false, 210, first, 20);
            Check(gesture.CopyKey(true, true, 510, first, 30) == 10);
            gesture.CopyKey(false, false, 520, first, 30);
            Check(gesture.CopyKey(true, true, 550, first, 40) == null);
            gesture.CopyKey(false, false, 560, first, 40);
            Check(gesture.CopyKey(true, true, 1051, first, 50) == null);
            gesture.CopyKey(false, false, 1060, first, 50);
            Check(gesture.CopyKey(true, true, 1100, second, 60) == null);
            gesture.CopyKey(false, false, 1110, second, 60);
            Check(gesture.CopyKey(true, false, 1150, second, 65) == null);
            gesture.CopyKey(false, false, 1160, second, 65);
            Check(gesture.CopyKey(true, true, 1200, second, 70) == null);
            gesture.CopyKey(false, false, 1210, second, 70);
            gesture.Reset();
            Check(gesture.CopyKey(true, true, uint.MaxValue - 30, second, 80) == null);
            gesture.CopyKey(false, false, uint.MaxValue - 20, second, 80);
            Check(gesture.CopyKey(true, true, 20, second, 90) == 80);
        });

        test("旧划词和 PDF 设置可读取，双击复制开关与方向可保存", () =>
        {
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, """{"AutoSelection":false,"PdfCompatibility":false,"LanguageMode":2}""", Encoding.UTF8);
                var legacy = AppSettings.Load(file);
                Check(!legacy.QuickCopyTranslation && legacy.LanguageMode == 2);
                legacy.QuickCopyTranslation = true;
                legacy.LanguageMode = 7;
                legacy.Save(file);
                string payload = File.ReadAllText(file, Encoding.UTF8);
                var updated = AppSettings.Load(file);
                Check(updated.QuickCopyTranslation && updated.LanguageMode == 7 && !payload.Contains("AutoSelection") && !payload.Contains("PdfCompatibility"));
            }
            finally { File.Delete(file); }
        });

        test("朗读按文字匹配中英日韩，纯汉字日文采用翻译方向提示", () =>
        {
            Check(TextLanguage.SpeechLanguage("English text") == "en");
            Check(TextLanguage.SpeechLanguage("简体中文") == "zh-Hans");
            Check(TextLanguage.SpeechLanguage("日本語の文章", "zh-CN") == "ja");
            Check(TextLanguage.SpeechLanguage("한국어 문장") == "ko");
            Check(TextLanguage.SpeechLanguage("東京都", "ja") == "ja");
            Check(TextLanguage.SpeechLanguage("123", "ko") == "ko");
        });

        test("翻译历史只保存五个字段，保留最近 100 条，支持搜索、删除与清空", () =>
        {
            string directory = Directory.CreateTempSubdirectory("ShiyiHistory-").FullName;
            string file = Path.Combine(directory, "history.json");
            try
            {
                var history = new TranslationHistory(file);
                var baseline = DateTimeOffset.Now;
                for (int i = 0; i < 103; i++)
                    history.Add(new(baseline.AddSeconds(i), "Source " + i, "中文 " + i, i % 8, "模拟引擎"));
                history = new TranslationHistory(file);
                Check(history.Search().Count == TranslationHistory.Limit && history.Search()[0].Source == "Source 102");
                Check(history.Search("source 0").Count == 0 && history.Search(" sOuRcE 102 ").Count == 1);
                Check(history.Search("中文 101").Single().Direction == 5 && history.Search("模拟引擎").Count == TranslationHistory.Limit);
                using var json = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
                Check(json.RootElement[0].EnumerateObject().Select(property => property.Name)
                    .SequenceEqual(new[] { "Time", "Source", "Translation", "Direction", "Engine" }));
                history.Delete(history.Search("Source 102").Single());
                Check(new TranslationHistory(file).Search("Source 102").Count == 0 && history.Search().Count == 99);
                history.Clear();
                Check(new TranslationHistory(file).Search().Count == 0);
            }
            finally { File.Delete(file); Directory.Delete(directory); }
        });
    }
}

internal sealed class TestEventStream(string start, string rest) : Stream
{
    readonly byte[] initial = Encoding.UTF8.GetBytes(start);
    readonly byte[] ending = Encoding.UTF8.GetBytes(rest);
    readonly TaskCompletionSource<bool> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int position;

    public void Finish() => release.TrySetResult(true);

    public HttpResponseMessage Reply() => new(HttpStatusCode.OK)
    {
        Content = new StreamContent(this) { Headers = { ContentType = new MediaTypeHeaderValue("text/event-stream") } }
    };

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (position >= initial.Length) await release.Task.WaitAsync(cancellationToken);
        return ReadAvailable(buffer);
    }

    int ReadAvailable(Memory<byte> buffer)
    {
        var bytes = position < initial.Length ? initial : ending;
        int offset = position < initial.Length ? position : position - initial.Length;
        int count = Math.Min(buffer.Length, bytes.Length - offset);
        bytes.AsMemory(offset, count).CopyTo(buffer);
        position += count;
        return count;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => position; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
