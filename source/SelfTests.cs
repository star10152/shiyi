using System.Text;

namespace Shiyi;

internal static class SelfTests
{
    public static int Run(string path, bool includeOnline = true)
    {
        var lines = new List<string>(); int failed = 0;
        void Test(string name, Action action)
        {
            try { action(); lines.Add("PASS  " + name); }
            catch (Exception e) { lines.Add("FAIL  " + name + " : " + e.Message); failed++; }
        }
        void Assert(bool condition) { if (!condition) throw new Exception("断言失败"); }
        Test("UTF-8 分段不超过 API 字节限制且无丢字", () =>
        {
            string text = string.Concat(Enumerable.Repeat("English words. 中文段落。😀𠀀\n", 120));
            var parts = TranslationService.Split(text);
            Assert(parts.Count > 1 && string.Concat(parts) == text && parts.All(p => Encoding.UTF8.GetByteCount(p) <= 480));
        });
        Test("超长无空格文本及增补平面字符安全分段", () =>
        {
            string text = new string('a', 1100) + string.Concat(Enumerable.Repeat("𠀀😀", 100));
            var parts = TranslationService.Split(text);
            Assert(string.Concat(parts) == text && parts.All(p => Encoding.UTF8.GetByteCount(p) <= 480 && !p.Contains('�')));
        });
        Test("空文本分段", () => Assert(TranslationService.Split("").Count == 0));
        Test("自动翻译方向及手动覆盖", () => Assert(TranslationService.PairFor("你好", 0) == "zh-CN|en" && TranslationService.PairFor("Hello", 0) == "en|zh-CN" && TranslationService.PairFor("中文", 1) == "en|zh-CN"));
        Test("响应解码 HTML 实体", () => Assert(TranslationService.Parse("{\"responseStatus\":200,\"responseData\":{\"translatedText\":\"Tom &amp; Jerry\"}}") == "Tom & Jerry"));
        Test("翻译记忆中的双重 Unicode 转义", () => Assert(TranslationService.Parse("{\"responseStatus\":200,\"responseData\":{\"translatedText\":\"\\\\u4f60\\\\u597d\"}}") == "你好"));
        Test("拒绝额度耗尽与错误响应", () =>
        {
            foreach (string json in new[] { "{\"responseStatus\":403}", "{\"responseStatus\":200,\"quotaFinished\":true}", "{\"responseStatus\":200,\"responseData\":{}}" })
            { bool rejected = false; try { TranslationService.Parse(json); } catch (InvalidOperationException) { rejected = true; } Assert(rejected); }
        });
        Test("反向框选与边界裁切", () => Assert(ScreenCapture.Selection(new Point(200, 150), new Point(30, 40), new Size(400, 300)) == new Rectangle(30, 40, 170, 110) && ScreenCapture.Selection(new Point(-50, -30), new Point(20, 15), new Size(400, 300)) == new Rectangle(0, 0, 20, 15)));
        Test("截图裁剪像素精确", () =>
        {
            using var source = new Bitmap(40, 30); source.SetPixel(11, 9, Color.Red);
            using var result = ScreenCapture.Crop(source, new Rectangle(10, 8, 12, 9));
            Assert(result.Width == 12 && result.Height == 9 && result.GetPixel(1, 1).ToArgb() == Color.Red.ToArgb());
        });
        Test("剪贴板图片实际读写及文字恢复", () =>
        {
            using var original = ClipboardTests.Retry(ClipboardService.Snapshot);
            try
            {
                ClipboardTests.Retry(() => Clipboard.SetText("拾译 UTF-8 测试"));
                using var text = ClipboardTests.Retry(ClipboardService.Snapshot);
                using var bitmap = new Bitmap(17, 19);
                ClipboardTests.Retry(() => Clipboard.SetImage(bitmap));
                using var pasted = ClipboardTests.Retry(() => Clipboard.GetImage());
                Assert(pasted != null && pasted.Width == 17 && pasted.Height == 19);
                Assert(ClipboardTests.Retry(() => text.Restore()));
                Assert(ClipboardTests.Retry(() => Clipboard.GetText()) == "拾译 UTF-8 测试");
            }
            finally { ClipboardTests.Retry(() => original.Restore()); }
        });
        Test("快捷键显示与配置校验", () => Assert(new GlobalShortcut(3, Keys.Q).ToString() == "Ctrl + Alt + Q" && AppSettings.ValidKey(Keys.F12) && !AppSettings.ValidKey(Keys.Escape)));
        Test("旧配置沿用原快捷键，截图翻译默认 Alt + W", () =>
        {
            var legacy = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"TranslateModifiers\":2,\"TranslateKey\":70}")!;
            Assert(legacy.Shortcuts.Translate == new GlobalShortcut(2, Keys.F) && legacy.Shortcuts.ScreenshotTranslate == new GlobalShortcut(1, Keys.W));
        });
        Test("截图翻译快捷键可持久化，三组快捷键均参与重复检查", () =>
        {
            var settings = new AppSettings { ScreenshotTranslateModifiers = 6, ScreenshotTranslateKey = Keys.F9 };
            var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;
            var keys = restored.Shortcuts;
            Assert(keys.ScreenshotTranslate.ToString() == "Ctrl + Shift + F9" && !keys.HasDuplicates);
            Assert((keys with { ScreenshotTranslate = keys.Translate }).HasDuplicates && (keys with { ScreenshotTranslate = keys.Capture }).HasDuplicates);
            restored.ScreenshotTranslateKey = Keys.Escape;
            Assert(restored.Shortcuts.WithDefaultsForInvalidKeys().ScreenshotTranslate == new GlobalShortcut(1, Keys.W));
        });
        Test("OCR 中文无行间空格，英文补空格并保留断行连字符", () =>
        {
            Assert(ScreenshotOcr.MergeLines(new[] { " 中 文第一行 ", "", "第二行，", "𠀀 字。" }) == ("中文第一行第二行，𠀀字。", false));
            Assert(ScreenshotOcr.MergeLines(new[] { "The first line", "continues with a well-", "known fact", "." }) == ("The first line continues with a well-known fact.", false));
            Assert(ScreenshotOcr.MergeLines(new[] { "transla\u00AD", "tion", "中英混合", "with English words" }) == ("translation中英混合with English words", false));
        });
        Test("OCR 空选区与 3000 字符截断保留完整 Unicode 字符", () =>
        {
            string prefix = new string('汉', TranslationService.MaxTextLength - 1);
            Assert(ScreenshotOcr.MergeLines(new[] { " ", "\t" }) == ("", false));
            Assert(ScreenshotOcr.MergeLines(new[] { prefix + "字" }) == (prefix + "字", false));
            Assert(ScreenshotOcr.MergeLines(new[] { prefix, "𠀀字" }) == (prefix, true));
        });
        var ocrLanguages = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages;
        if (ocrLanguages.Count == 0) lines.Add("SKIP  未安装任何 OCR 语言包。");
        else Test("OCR 小字号英文识别与语言包回退", () =>
        {
            using var image = new Bitmap(420, 48);
            using (var graphics = Graphics.FromImage(image))
            {
                graphics.Clear(Color.White);
                graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using var font = new Font("Segoe UI", 9.5f);
                graphics.DrawString("Window transitions should remain smooth and complete.", font, Brushes.Black, 2, 10);
            }
            var (text, notice) = ScreenshotOcr.ReadAsync(image, 1).GetAwaiter().GetResult();
            lines.Add("      英文 OCR：" + text);
            if (!ocrLanguages.Any(language => language.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)))
                Assert(notice.Contains("未安装英文 OCR") && notice.Contains("已改用"));
            Assert(text.Contains("Window", StringComparison.OrdinalIgnoreCase)
                && text.Contains("transitions", StringComparison.OrdinalIgnoreCase)
                && text.Contains("smooth", StringComparison.OrdinalIgnoreCase)
                && text.Contains("complete", StringComparison.OrdinalIgnoreCase));
        });
        Test("API 余额地址解析与 DeepSeek / 兼容格式解析", () =>
        {
            var ds = new TranslationOptions(TranslationProvider.DeepSeek, "https://api.deepseek.com/v1", "deepseek-chat", "sk-test");
            Assert(ApiBalance.Endpoint(ds).ToString() == "https://api.deepseek.com/user/balance");
            var parsed = ApiBalance.Parse("""{"is_available":true,"balance_infos":[{"currency":"CNY","total_balance":"18.50","granted_balance":"2.00","topped_up_balance":"16.50"}]}""");
            Assert(parsed.Supported && parsed.Summary == "余额 ¥18.50" && parsed.Detail.Contains("充值 ¥16.50") && parsed.Detail.Contains("赠金 ¥2.00"));
            var exhausted = ApiBalance.Parse("""{"is_available":false,"balance_infos":[{"currency":"USD","total_balance":"0.00"}]}""");
            Assert(exhausted.Supported && exhausted.Summary == "余额 $0.00 (已用尽)");
            Assert(!ApiBalance.Parse("{}").Supported);
        });
        Test("开机自启命令正确引用 EXE 路径，启停与静默参数使用虚拟存储", () =>
        {
            string executable = Path.Combine("D:" + Path.DirectorySeparatorChar, "应用 文件夹", "拾译", "Shiyi.exe");
            string? stored = null;
            var startup = new AutoStart(executable, () => stored, command => stored = command);
            Assert(!startup.Enabled);
            startup.Enabled = true;
            Assert(startup.Enabled && stored == (char)34 + executable + (char)34 + " --tray");
            stored = "其他命令 --tray";
            Assert(!startup.Enabled);
            startup.Enabled = false;
            Assert(stored == null && !startup.Enabled);
            Assert(Program.StartsInTray(new[] { "--tray" }) && Program.StartsInTray(new[] { "--TRAY" }));
            Assert(!Program.StartsInTray(new[] { "--tray-other" }) && !Program.StartsInTray(Array.Empty<string>()));
        });
        Test("截图取字传递选区和识别方向，成功复制全文且空结果保留剪贴板", () =>
        {
            using var selected = new Bitmap(150, 80);
            const string text = "中 𠀀 English";
            string? clipboard = null;
            Task Copy(string value) { clipboard = value; return Task.CompletedTask; }
            Task<(string, string)> Recognize(Bitmap image, int direction)
            {
                Assert(image == selected && direction == 2);
                return Task.FromResult((text, "语言包提示"));
            }
            var originalContext = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                var copied = ScreenshotOcr.CopyTextAsync(selected, 2, Recognize, Copy).GetAwaiter().GetResult();
                Assert(copied.Found && clipboard == text && copied.Message == "已识别并复制 9 字。 语言包提示");
                var blank = ScreenshotOcr.CopyTextAsync(selected, 2, (_, _) => Task.FromResult((" ", "")), Copy).GetAwaiter().GetResult();
                Assert(!blank.Found && clipboard == text);
                string longText = new('字', 3500);
                var merged = ScreenshotOcr.MergeLines(new[] { longText }, limitForTranslation: false);
                Assert(merged.Text == longText && !merged.Truncated);
            }
            finally { SynchronizationContext.SetSynchronizationContext(originalContext); }
        });
        CaptureTests.Register(Test);
        ClipboardTests.Register(Test);
        ApiTests.Register(Test);
        UpgradeTests.Register(Test);
        if (includeOnline)
        {
        Test("在线英译中真实请求", () =>
        {
            using var service = new TranslationService();
            string result = service.TranslateAsync("Hello world!", "en|zh-CN", CancellationToken.None).GetAwaiter().GetResult();
            Assert(TranslationService.ContainsChinese(result)); lines.Add("      译文：" + result);
        });
        Test("在线中译英真实请求", () =>
        {
            using var service = new TranslationService();
            string result = service.TranslateAsync("你好，世界！", "zh-CN|en", CancellationToken.None).GetAwaiter().GetResult();
            Assert(!string.IsNullOrWhiteSpace(result) && !TranslationService.ContainsChinese(result)); lines.Add("      译文：" + result);
        });
        }
        else lines.Add("SKIP  两项免费在线翻译检查（--offline）；模拟 API 检查照常执行。");
        lines.Add($"\n结果：{lines.Count(l => l.StartsWith("PASS"))} 项通过，{failed} 项失败。");
        File.WriteAllLines(Path.GetFullPath(path), lines, new UTF8Encoding(false)); return failed == 0 ? 0 : 1;
    }
}
