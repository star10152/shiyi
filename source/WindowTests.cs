using System.Text;

namespace Shiyi;

internal static class WindowTests
{
    public static int Run(string file)
    {
        var lines = new List<string>(); int failed = 0;
        void Check(bool value) { if (!value) throw new InvalidOperationException("窗口行为不符合预期"); }
        void Pump() { for (int i = 0; i < 5; i++) Application.DoEvents(); }
        void WaitFor(Func<bool> ready, Func<string> message)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!ready() && DateTime.UtcNow < deadline) { Pump(); Thread.Sleep(15); }
            if (!ready()) throw new InvalidOperationException(message());
        }
        void Test(string name, Action action)
        {
            try { action(); lines.Add("PASS  " + name); }
            catch (Exception e) { failed++; lines.Add("FAIL  " + name + " : " + e.Message); }
        }
        void Click(System.Windows.Controls.Primitives.ButtonBase button)
        {
            Check(button.IsVisible && button.IsEnabled);
            var hit = button.InputHitTest(new System.Windows.Point(button.ActualWidth / 2, button.ActualHeight / 2));
            Check(hit != null);
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        var screen = Screen.FromPoint(Native.CursorPoint()); var area = screen.WorkingArea;
        var point = new Point(area.Left + 40, area.Top + 40);
        using var popup = new TranslationPopup();
        popup.Loading("窗口检查", point); Pump(); popup.Complete("简短译文。"); Pump();
        int shortHeight = popup.Height;
        Test("短译文首次显示在鼠标附近的紧凑窗口", () =>
            Check(shortHeight >= 200 && popup.Visible && area.Contains(popup.Bounds) &&
                popup.Left - point.X is >= 10 and <= 40 && popup.Top - point.Y is >= 12 and <= 45));
        Test("长译文自动增高", () =>
        {
            popup.Complete(string.Join("\n", Enumerable.Repeat("译文随内容自动增高，便于连续阅读长段文字。", 24))); Pump();
            Check(popup.Height > shortHeight && area.Contains(popup.Bounds));
        });
        Test("超长译文限制在屏幕工作区，保留滚动条", () =>
        {
            popup.Complete(string.Join("\n", Enumerable.Repeat("这是一行用于验证屏幕边界的长译文。", 400))); Pump();
            var output = popup.View.Result;
            Check(area.Contains(popup.Bounds) && popup.Height <= area.Height && output.ExtentHeight > output.ViewportHeight && output.VerticalScrollBarVisibility == System.Windows.Controls.ScrollBarVisibility.Auto);
            output.ScrollToEnd(); Pump(); Check(output.VerticalOffset > 0);

        });
        Test("短译文在长译文之后恢复紧凑高度", () => { popup.Complete("简短译文。"); Pump(); Check(popup.Height == shortHeight); });
        Test("置顶按钮固定浮窗，点击外部不会关闭", () =>
        {
            var button = popup.View.Pin;
            Click(button); Pump();
            popup.DismissForOutsideClick(new Point(area.Right - 1, area.Bottom - 1));
            Check(popup.Pinned && popup.TopMost && popup.Visible && popup.View.PinLabel.Text == "已置顶" && button.IsChecked == true);
        });
        Test("固定后再次翻译保持位置", () =>
        {
            var before = popup.Location;
            popup.Loading("新选中文字", new Point(area.Right - 50, area.Bottom - 50)); popup.Complete("另一条简短译文。"); Pump();
            Check(popup.Location == before && popup.Pinned);
        });
        Test("取消置顶后恢复外部点击自动关闭", () =>
        {
            Click(popup.View.Pin);
            popup.DismissForOutsideClick(new Point(area.Right - 1, area.Bottom - 1)); Check(!popup.Pinned && !popup.Visible);
        });
        Test("靠近屏幕底部时增高仍完整可见", () =>
        {
            popup.Loading("屏幕底部", new Point(area.Right - 20, area.Bottom - 20));
            popup.Complete(string.Join("\n", Enumerable.Repeat("译文自动增长，不越出屏幕。", 100))); Pump();
            Check(area.Contains(popup.Bounds));
        });
        Test("负坐标显示器及屏幕尺寸约束", () =>
        {
            var virtualArea = new Rectangle(-1920, -500, 1920, 1080);
            var fitted = WindowSizing.Fit(new Size(700, 2000), new Point(-120, 400), virtualArea, 12);
            Check(virtualArea.Contains(fitted) && fitted.Height == 1056);
        });
        Test("置顶偏好可序列化且兼容旧设置", () =>
        {
            var saved = new AppSettings { MainTopMost = true, PopupPinned = true };
            var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(System.Text.Json.JsonSerializer.Serialize(saved))!;
            var previous = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
            Check(restored.MainTopMost && restored.PopupPinned && !previous.MainTopMost && !previous.PopupPinned);
        });
        Test("浮窗标题按钮在各显示器完整显示且不相互遮挡", () =>
        {
            popup.Pinned = false;
            foreach (var display in Screen.AllScreens)
            {
                popup.Loading("按钮布局检查", new Point(display.WorkingArea.Left + 30, display.WorkingArea.Top + 30)); Pump();
                popup.Pinned = true; Pump();
                var pin = popup.View.Pin;
                var close = popup.View.ClosePopup;
                var origin = new System.Windows.Point();
                var header = popup.View.Header;
                var pinRect = new System.Windows.Rect(pin.TranslatePoint(origin, header), pin.RenderSize);
                var closeRect = new System.Windows.Rect(close.TranslatePoint(origin, header), close.RenderSize);
                var headerRect = new System.Windows.Rect(origin, header.RenderSize);
                Check(headerRect.Contains(pinRect) && headerRect.Contains(closeRect));
                Check(pinRect.Right <= closeRect.Left && pin.ActualHeight >= 28 && pin.ActualWidth > 50);
                popup.Pinned = false;
            }
        });
        Test("浮窗以快捷译文显示，流光条与朗读按钮随翻译状态切换", () =>
        {
            popup.Loading("新译文", point); Pump();
            Check(popup.Text.Contains("快捷译文") && popup.View.ResultProgress.IsVisible && !popup.View.Speak.IsEnabled);
            popup.AppendTranslation("流式首段"); Pump();
            Check(popup.View.Result.Text == "流式首段");
            popup.Complete("流式首段与结尾"); Pump();
            Check(!popup.View.ResultProgress.IsVisible && popup.View.Speak.IsEnabled);
        });
        Test("窗口切换后不再读取复制内容，Alt+Q 也不会向新窗口发送复制", () =>
        {
            uint before = Native.GetClipboardSequenceNumber();
            bool rejected = false;
            try { ClipboardService.ReadSelectionAsync(Keys.Q, new IntPtr(-2)).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { rejected = true; }
            var read = ClipboardService.ReadCopiedTextAsync(new IntPtr(-2), before, () => true);
            WaitFor(() => read.IsCompleted, () => "等待剪贴板读取超时");
            Check(rejected && read.GetAwaiter().GetResult().Length == 0 && before == Native.GetClipboardSequenceNumber());
        });
        popup.Hide();

        var settings = new AppSettings
        {
            MainTopMost = true, QuickCopyTranslation = false,
            CaptureModifiers = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT, CaptureKey = Keys.F9
        };
        string testFolder = Directory.CreateTempSubdirectory("ShiyiWindows-").FullName;
        string settingsFile = Path.Combine(testFolder, "settings.json");
        string historyFile = Path.Combine(testFolder, "history.json");
        var requests = new List<(Uri Endpoint, string? Key, string Body)>();
        var fixture = new Rectangle(area.Left + 30, area.Top + 75, 480, 120);
        Bitmap FixtureDesktop(Rectangle bounds)
        {
            var bitmap = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);
            using var font = new Font("Microsoft YaHei UI", 30);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            graphics.Clear(Color.White);
            var textBounds = fixture;
            textBounds.Offset(-bounds.X, -bounds.Y);
            graphics.DrawString("中文截图测试", font, Brushes.Black, textBounds, format);
            return bitmap;
        }
        try
        {
            var stub = new TranslationStub(requests);
            string? runCommand = null, copiedText = null;
            bool chineseOcr = Windows.Media.Ocr.OcrEngine.IsLanguageSupported(new Windows.Globalization.Language("zh-Hans"));
            var autoStart = new AutoStart(Application.ExecutablePath, () => runCommand, command => runCommand = command);
            using var main = new MainForm(settings, new TranslationService(stub), settingsFile, FixtureDesktop, autoStart,
                (image, direction) => ScreenshotOcr.CopyTextAsync(image, direction,
                    chineseOcr ? null : (_, _) => Task.FromResult(("中文截图测试", "")),
                    text => { copiedText = text; return Task.CompletedTask; }));
            ToolStripMenuItem TrayItem(string label) => main.TrayMenu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == label);

            Test("静默托盘启动已创建句柄、启用全局快捷键和复制监听，主窗口保持隐藏", () =>
            {
                main.StartInTray(); Pump();
                Check(!main.Visible && main.IsHandleCreated && main.View.QuickCopy.IsEnabled);
                Check(!main.View.CaptureTag.ToolTip.ToString()!.Contains("冲突"));
            });
            main.Show(); Pump();
            Test("托盘开机自启菜单使用注入存储，重新打开时同步状态", () =>
            {
                var menu = main.TrayMenu;
                var item = TrayItem("开机自启");
                menu.Show(point); Pump();
                Check(!item.Checked);
                item.PerformClick();
                Check(item.Checked && runCommand == AutoStart.FormatCommand(Application.ExecutablePath));
                menu.Close();
                runCommand = null;
                menu.Show(point); Pump();
                Check(!item.Checked);
                item.PerformClick(); item.PerformClick();
                menu.Close();
                Check(!item.Checked && runCommand == null);
            });
            var workspace = main.View;
            var origin = new System.Windows.Point();
            System.Windows.Rect BoundsIn(System.Windows.FrameworkElement element, System.Windows.UIElement parent)
                => new(element.TranslatePoint(origin, parent), element.RenderSize);
            void CheckWorkspace()
            {
                workspace.UpdateLayout();
                var cards = new System.Windows.Rect(origin, workspace.Cards.RenderSize);
                var source = BoundsIn(workspace.SourceCard, workspace.Cards);
                var result = BoundsIn(workspace.ResultCard, workspace.Cards);
                Check(cards.Contains(source) && cards.Contains(result) && source.Width >= 245 && source.Height > 250);
                Check(Math.Abs(source.Width - result.Width) <= 1 && source.Top == result.Top && source.Height == result.Height);
                Check(result.Left - source.Right is >= 12 and <= 16);
                var surface = new System.Windows.Rect(origin, workspace.Surface.RenderSize);
                var toolbar = new System.Windows.FrameworkElement[] { workspace.Direction, workspace.QuickCopy, workspace.Pin };
                var toolbarBounds = toolbar.Select(control => BoundsIn(control, workspace.Surface)).ToArray();
                Check(toolbarBounds.All(surface.Contains));
                for (int i = 1; i < toolbarBounds.Length; i++) Check(toolbarBounds[i - 1].Right <= toolbarBounds[i].Left);
                foreach (var child in new System.Windows.FrameworkElement[] { workspace.Count, workspace.Translate, workspace.Clear, workspace.Copy, workspace.SpeakSource, workspace.SpeakResult, workspace.Privacy })
                    Check(surface.Contains(BoundsIn(child, workspace.Surface)));
            }
            void CheckDialog<T>(Action open, Action<T> inspect) where T : Form
            {
                using var timer = new System.Windows.Forms.Timer { Interval = 60 };
                bool shown = false;
                Exception? error = null;
                var deadline = DateTime.UtcNow.AddSeconds(4);
                timer.Tick += (_, _) =>
                {
                    var dialog = Application.OpenForms.OfType<T>().SingleOrDefault(form => form.Visible);
                    if (dialog == null)
                    {
                        if (DateTime.UtcNow >= deadline)
                        {
                            timer.Stop();
                            foreach (var unexpected in Application.OpenForms.Cast<Form>().Where(form => form.Modal && form is not ApiSettingsDialog).ToArray())
                                unexpected.Close();
                        }
                        return;
                    }
                    timer.Stop();
                    shown = true;
                    try
                    {
                        Check(dialog.Owner != null && dialog.TopMost == dialog.Owner.TopMost && Screen.FromControl(dialog.Owner).WorkingArea.Contains(dialog.Bounds));
                        inspect(dialog);
                    }
                    catch (Exception e) { error = e; }
                    finally { if (!dialog.IsDisposed && dialog.DialogResult == DialogResult.None) dialog.Close(); }
                };
                timer.Start();
                open();
                WaitFor(() => shown, () => "设置窗口未显示。 " + workspace.StatusText.Text);
                if (error != null) throw error;
                Pump();
            }
            Test("API 设置通过侧栏打开并能显示附加提示词窗口", () =>
                CheckDialog<ApiSettingsDialog>(() => Click(workspace.Api), api =>
                {
                    Check(api.View.IsVisible && api.View.Provider.Items.Count == 3);
                    api.View.Provider.SelectedIndex = (int)TranslationProvider.DeepSeek;
                    CheckDialog<TranslationPromptDialog>(() => Click(api.View.EditPrompt), prompt =>
                    {
                        Check(prompt.View.IsVisible && prompt.Owner == api);
                        Click(prompt.View.Example);
                        Check(prompt.PromptText == TranslationPromptDialog.NaturalChineseExample);
                    });
                }));
            Test("快捷键设置通过侧栏打开", () =>
                CheckDialog<ShortcutDialog>(() => Click(workspace.Shortcuts), shortcuts =>
                    Check(shortcuts.View.IsVisible && shortcuts.View.TranslateKey.Items.Count == 38 &&
                        Equals(shortcuts.View.ScreenshotTranslateKey.SelectedItem, Keys.W))));
            const string resultText = "模拟译文";
            void ApplyProvider(TranslationProvider provider)
            {
                CheckDialog<ApiSettingsDialog>(() => Click(workspace.Api), api =>
                {
                    api.View.Provider.SelectedIndex = (int)provider;
                    api.View.Secret.Password = "window-test-key";
                    if (provider == TranslationProvider.Custom)
                    {
                        api.View.Address.Text = "https://example.test/v1";
                        api.View.Model.Text = "custom-test";
                    }
                    Click(api.View.Save);
                });
                var saved = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(settingsFile))!;
                Check(settings.Provider == provider && saved.Provider == provider && workspace.Privacy.Text.Contains(TranslationOptions.ProviderName(provider))
                    && workspace.EngineBadge.Text == "● " + TranslationOptions.ProviderName(provider));
            }
            void CheckRequest(TranslationProvider provider, string source)
            {
                var sent = requests[^1];
                Check(sent.Endpoint.Host == (provider == TranslationProvider.DeepSeek ? "api.deepseek.com" : "example.test"));
                Check(sent.Key == "window-test-key");
                using var body = System.Text.Json.JsonDocument.Parse(sent.Body);
                Check(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString() == source);
            }
            TranslationPopup? SelectionPopup() => main.Popup.Visible ? main.Popup : null;
            void TranslateByShortcut(string source)
            {
                main.OpenMain(); Pump();
                workspace.Input.Text = source;
                workspace.Input.Focus();
                workspace.Input.SelectAll();
                _ = FluentViews.RunOnUiAsync(workspace, () => main.TranslateSelectionAsync(main.Handle, point));
            }

            Test("API 保存后立即更新引擎徽章和隐私说明，文字与快捷键翻译切换服务", () =>
            {
                foreach (var provider in new[] { TranslationProvider.DeepSeek, TranslationProvider.Custom })
                {
                    ApplyProvider(provider);
                    string source = "Typed translation " + provider;
                    workspace.Input.Text = source;
                    Click(workspace.Translate);
                    WaitFor(() => workspace.Output.Text == resultText, () => workspace.StatusText.Text);
                    CheckRequest(provider, source);
                    source = "Selected text " + provider;
                    TranslateByShortcut(source);
                    var foreground = Native.GetForegroundWindow();
                    WaitFor(() => SelectionPopup()?.View.Result.Text == resultText, () => workspace.StatusText.Text);
                    CheckRequest(provider, source);
                    Check(Native.GetForegroundWindow() == foreground);
                    SelectionPopup()!.Hide();
                }
            });
            Test("快捷译文与主界面同步显示流式首段，完成才开放朗读和复制", () =>
            {
                stub.Stream = new TestEventStream("data: {\"choices\":[{\"delta\":{\"content\":\"首段\"}}]}\n\n",
                    "data: {\"choices\":[{\"delta\":{\"content\":\"结尾\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n");
                TranslateByShortcut("Stream into both views");
                WaitFor(() => main.Popup.View.Result.Text == "首段", () => workspace.StatusText.Text);
                Check(workspace.Output.Text == "首段" && workspace.ResultProgress.IsVisible && main.Popup.View.ResultProgress.IsVisible);
                Check(!workspace.SpeakResult.IsEnabled && !main.Popup.View.Copy.IsEnabled);
                stub.Stream.Finish();
                WaitFor(() => workspace.SpeakResult.IsEnabled, () => workspace.StatusText.Text);
                Check(workspace.Output.Text == "首段结尾" && main.Popup.View.Result.Text == workspace.Output.Text);
                Check(!workspace.ResultProgress.IsVisible && !main.Popup.View.ResultProgress.IsVisible && main.Popup.View.Speak.IsEnabled);
                main.Popup.Hide();
            });
            Test("已置顶的快捷译文被新流式请求替换时保持窗口位置", () =>
            {
                main.Popup.Pinned = true;
                stub.Stream = new TestEventStream("data: {\"choices\":[{\"delta\":{\"content\":\"旧开头\"}}]}\n\n", "");
                TranslateByShortcut("First pinned stream");
                WaitFor(() => main.Popup.View.Result.Text == "旧开头", () => workspace.StatusText.Text);
                var oldPosition = main.Popup.Location;
                stub.Stream = null;
                _ = FluentViews.RunOnUiAsync(workspace,
                    () => main.TranslateSelectionAsync(main.Handle, new Point(area.Right - 30, area.Bottom - 30)));
                WaitFor(() => main.Popup.View.Result.Text == resultText, () => workspace.StatusText.Text);
                Check(main.Popup.Pinned && main.Popup.Location == oldPosition && !main.Popup.View.ResultProgress.IsVisible);
                main.Popup.Pinned = false;
                main.Popup.Hide();
            });
            Test("清空立即取消流式翻译，清除两栏与进度且不写入历史", () =>
            {
                stub.Stream = new TestEventStream("data: {\"choices\":[{\"delta\":{\"content\":\"部分译文\"}}]}\n\n", "data: [DONE]\n\n");
                workspace.Input.Text = "Canceled stream";
                Click(workspace.Translate);
                WaitFor(() => workspace.Output.Text == "部分译文", () => workspace.StatusText.Text);
                Click(workspace.Clear);
                stub.Stream.Finish();
                Pump();
                Check(workspace.Input.Text == "" && workspace.Output.Text == "" && !workspace.ResultProgress.IsVisible);
                Check(new TranslationHistory(historyFile).Search("Canceled stream").Count == 0);
            });
            Test("历史入口打开列表，搜索并回填双栏，无需发送翻译请求", () =>
            {
                stub.Stream = null;
                workspace.Input.Text = "";
                int before = requests.Count;
                CheckDialog<HistoryDialog>(() => Click(workspace.History), dialog =>
                {
                    dialog.View.Search.Text = "Stream into both";
                    Check(dialog.View.Entries.Items.Count == 1);
                    dialog.View.Entries.SelectedIndex = 0;
                    Click(dialog.View.Restore);
                });
                Check(workspace.Input.Text == "Stream into both views" && workspace.Output.Text == "首段结尾" && requests.Count == before);
                Check(workspace.Direction.Items.Count == 8 && workspace.SpeakSource.IsEnabled && workspace.SpeakResult.IsEnabled);
            });
            Test("快捷键翻译未配置 API 时显示可读浮窗错误", () =>
            {
                var previous = settings.ApiConfiguration;
                try
                {
                    settings.ApplyApi(new(TranslationProvider.DeepSeek, "https://api.deepseek.com", "deepseek-flash", ""));
                    int before = requests.Count;
                    TranslateByShortcut("Missing key test");
                    WaitFor(() => SelectionPopup()?.View.Result.Text.Contains("API Key") == true, () => workspace.StatusText.Text);
                    Check(!SelectionPopup()!.View.Copy.IsEnabled && requests.Count == before);
                }
                finally { settings.ApplyApi(previous); SelectionPopup()?.Hide(); }
            });
            Test("截图翻译快捷键被占用时标记具体冲突", () =>
            {
                using var other = new Form();
                uint modifiers = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT;
                Check(Native.RegisterHotKey(other.Handle, 10, modifiers, (uint)Keys.F8));
                try
                {
                    CheckDialog<ShortcutDialog>(() => Click(workspace.ScreenshotTranslateTag), shortcuts =>
                    {
                        shortcuts.View.ScreenshotTranslateMod.SelectedIndex = shortcuts.View.ScreenshotTranslateMod.Items.Count - 1;
                        shortcuts.View.ScreenshotTranslateKey.SelectedItem = Keys.F8;
                        Click(shortcuts.View.Save);
                    });
                    Check(workspace.ScreenshotTranslateTag.ToolTip.ToString()!.Contains("冲突") &&
                        workspace.StatusText.Text.Contains("截图翻译 Ctrl + Alt + Shift + F8"));
                }
                finally { Native.UnregisterHotKey(other.Handle, 10); }
            });
            if (Windows.Media.Ocr.OcrEngine.IsLanguageSupported(new Windows.Globalization.Language("zh-Hans")))
            {
                Test("截图翻译复用选区并在本机 OCR，译文使用当前 API", () =>
                {
                    workspace.Direction.SelectedIndex = 2;
                    uint clipboardBefore = Native.GetClipboardSequenceNumber();
                    bool selected = false;
                    bool sentDrag = false;
                    using var timer = new System.Windows.Forms.Timer { Interval = 45 };
                    timer.Tick += (_, _) =>
                    {
                        var overlay = Application.OpenForms.OfType<ScreenCapture>().FirstOrDefault(form => form.Visible);
                        if (overlay == null) return;
                        if (sentDrag) { timer.Stop(); overlay.Close(); return; }
                        sentDrag = true;
                        selected = !main.Visible;
                        IntPtr Parameter(Point screenPoint)
                        {
                            var point = overlay.PointToClient(screenPoint);
                            return new IntPtr((point.Y << 16) | (point.X & 0xffff));
                        }
                        Native.SendMessage(overlay.Handle, 0x0201, new IntPtr(1), Parameter(fixture.Location));
                        Native.SendMessage(overlay.Handle, 0x0202, IntPtr.Zero, Parameter(new Point(fixture.Right - 1, fixture.Bottom - 1)));
                    };
                    timer.Start();
                    Click(workspace.ScreenshotTranslate);
                    WaitFor(() => selected && workspace.Output.Text == resultText,
                        () => $"截图翻译未完成（选区完成={selected}）。 {workspace.StatusText.Text}");
                    if (workspace.Input.Text != "中文截图测试") throw new InvalidOperationException("合成截图识别结果：" + workspace.Input.Text);
                    Check(main.Visible && main.WindowState != FormWindowState.Minimized);
                    if (clipboardBefore != Native.GetClipboardSequenceNumber()) throw new InvalidOperationException("截图期间剪贴板被更新。");
                    CheckRequest(TranslationProvider.Custom, workspace.Input.Text);
                    workspace.Direction.SelectedIndex = 0;
                });
            }
            else lines.Add("SKIP  本机缺少简体中文 OCR 语言包，未运行真实窗口截图识别。");
            Test("主窗口最小尺寸下双栏等宽，工具栏和操作按钮完整显示", () =>
            {
                main.Size = main.MinimumSize; Pump();
                workspace.ShortcutTag(workspace.CaptureTag, "截图", "Ctrl + Alt + Shift + F12", false);
                workspace.ShortcutTag(workspace.ScreenshotTranslateTag, "截图翻译", "Ctrl + Alt + Shift + F12", false);
                workspace.ShortcutWarning.Visibility = System.Windows.Visibility.Visible;
                Pump(); CheckWorkspace();
                Check(new System.Windows.Rect(origin, workspace.Surface.RenderSize).Contains(BoundsIn(workspace.ShortcutWarning, workspace.Surface)));
                foreach (var tag in new[] { workspace.CaptureTag, workspace.ScreenshotTranslateTag })
                {
                    if (tag.Content is System.Windows.FrameworkElement chip) Check(BoundsIn(chip, tag).Right <= tag.ActualWidth);
                    else Check(false);
                }
            });
            Test("主窗口最大化、还原和从最小化打开后保留双栏及草稿", () =>
            {
                workspace.Input.Text = "双栏布局检查";
                workspace.Output.Text = "Side-by-side layout check.";
                var normalSize = main.Size;
                main.WindowState = FormWindowState.Maximized; Pump();
                Check(main.WindowState == FormWindowState.Maximized); CheckWorkspace();
                main.WindowState = FormWindowState.Normal; Pump();
                Check(main.Size == normalSize); CheckWorkspace();
                foreach (var state in new[] { FormWindowState.Normal, FormWindowState.Maximized })
                {
                    main.WindowState = state; Pump();
                    main.WindowState = FormWindowState.Minimized; Pump();
                    main.OpenMain(); Pump();
                    Check(main.WindowState == state); CheckWorkspace();
                }
                Check(workspace.Input.Text == "双栏布局检查" && workspace.Output.Text == "Side-by-side layout check.");
            });
            Test("双栏文本框保持行高，长译文可滚动到底", () =>
            {
                var output = workspace.Output;
                output.Text = "First line\nSecond line";
                Pump();
                var first = output.GetRectFromCharacterIndex(0);
                var second = output.GetRectFromCharacterIndex("First line\n".Length);
                double spacing = second.Y - first.Y;
                if (Math.Abs(spacing - 24) > 1) throw new InvalidOperationException($"文本行高为 {spacing:0.##}，预期 24");
                output.Text = string.Join("\n", Enumerable.Repeat("用于验证滚动的译文。", 300)); Pump();
                Check(output.ExtentHeight > output.ViewportHeight);
                output.ScrollToEnd(); Pump(); Check(output.VerticalOffset > 0);
            });

            void Mouse(ScreenCapture overlay, int message, Point screenPoint)
            {
                var local = overlay.PointToClient(screenPoint);
                Native.SendMessage(overlay.Handle, message, message == 0x0201 ? new IntPtr(1) : IntPtr.Zero,
                    new IntPtr((local.Y << 16) | (local.X & 0xffff)));
            }
            void Key(Form form, Keys key)
            {
                var handler = form.GetType().GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                object[] arguments = { Message.Create(form.Handle, 0x0100, IntPtr.Zero, IntPtr.Zero), key };
                Check(handler.Invoke(form, arguments) is true);
            }
            void SelectFrom(Action start, Action<ScreenCapture> finish)
            {
                Exception? error = null;
                bool selected = false;
                using var timer = new System.Windows.Forms.Timer { Interval = 40 };
                timer.Tick += (_, _) =>
                {
                    var overlay = Application.OpenForms.OfType<ScreenCapture>().FirstOrDefault(form => form.Visible);
                    if (overlay == null) return;
                    timer.Stop();
                    try
                    {
                        Mouse(overlay, 0x0201, fixture.Location);
                        Mouse(overlay, 0x0202, new Point(fixture.Right - 1, fixture.Bottom - 1));
                        finish(overlay);
                    }
                    catch (Exception e) { error = e; overlay.Close(); }
                    finally { selected = true; }
                };
                timer.Start(); start();
                WaitFor(() => selected, () => "截图选区未打开");
                if (error != null) throw error;
            }
            Test("托盘和截图工具栏均能取字，保留双栏且没有翻译请求", () =>
            {
                workspace.Direction.SelectedIndex = 2;
                workspace.Input.Text = "已有原文";
                workspace.Output.Text = "已有译文";
                int before = requests.Count;
                void ConfirmCopied()
                {
                    WaitFor(() => workspace.StatusText.Text.StartsWith("已识别并复制"), () => workspace.StatusText.Text);
                    Check(copiedText == "中文截图测试" && workspace.StatusText.Text.Contains("6 字"));
                    Check(workspace.Input.Text == "已有原文" && workspace.Output.Text == "已有译文" && requests.Count == before);
                }
                main.Hide();
                SelectFrom(() => TrayItem("截图取字").PerformClick(), _ => { });
                ConfirmCopied();
                Check(!main.Visible);
                main.OpenMain(); copiedText = null;
                SelectFrom(() => Click(workspace.Capture), overlay =>
                {
                    var toolbar = overlay.Controls.OfType<CaptureToolbar>().Single();
                    toolbar.Controls.OfType<Button>().Single(button => button.Text == "取字").PerformClick();
                });
                ConfirmCopied();
                Check(main.Visible);
                workspace.Direction.SelectedIndex = 0;
            });
            Test("截图文字确认和取消、Ctrl+Z 撤销、快捷贴图定位与滚轮缩放", () =>
            {
                var click = new Point(fixture.Left + 42, fixture.Top + 26);
                SelectFrom(() => Native.SendMessage(main.Handle, Native.WM_HOTKEY, new IntPtr(2), IntPtr.Zero), overlay =>
                {
                    Key(overlay, Keys.T);
                    Mouse(overlay, 0x0201, click);
                    Mouse(overlay, 0x0202, click);
                    overlay.Controls.OfType<TextBox>().Single().Text = "中 English";
                    Key(overlay, Keys.Control | Keys.Enter);
                    Check(!overlay.Controls.OfType<TextBox>().Any());
                    var undo = overlay.Controls.OfType<CaptureToolbar>().Single().Controls.OfType<Button>().Single(button => button.Text == "撤销");
                    Check(undo.Enabled);
                    Key(overlay, Keys.Control | Keys.Z);
                    Check(!undo.Enabled);

                    Mouse(overlay, 0x0201, click);
                    Mouse(overlay, 0x0202, click);
                    overlay.Controls.OfType<TextBox>().Single().Text = "应取消";
                    Key(overlay, Keys.Escape);
                    Check(overlay.Visible && !overlay.Controls.OfType<TextBox>().Any() && !undo.Enabled);
                    Mouse(overlay, 0x0201, click);
                    Mouse(overlay, 0x0202, click);
                    overlay.Controls.OfType<TextBox>().Single().Text = "点击框外确认";
                    var outside = new Point(fixture.Right - 22, fixture.Top + 28);
                    Mouse(overlay, 0x0201, outside);
                    Mouse(overlay, 0x0202, outside);
                    Check(!overlay.Controls.OfType<TextBox>().Any() && undo.Enabled);
                    Key(overlay, Keys.N);
                    Mouse(overlay, 0x0201, click);
                    Mouse(overlay, 0x0202, click);
                    Key(overlay, Keys.Control | Keys.T);
                });
                PinnedImageForm? pinned = null;
                WaitFor(() => (pinned = Application.OpenForms.OfType<PinnedImageForm>().SingleOrDefault())?.Visible == true, () => workspace.StatusText.Text);
                var pin = pinned!;
                var size = new Size(fixture.Width - 1, fixture.Height - 1);
                double scale = 1.25;
                var initial = PinnedImageForm.BoundsAt(size, fixture.Location, 1);
                Check(pin.Bounds == initial && pin.TopMost && !pin.ShowInTaskbar && main.Visible);
                int wheelDelta = 120 << 16;
                Native.SendMessage(pin.Handle, 0x020A, new IntPtr(wheelDelta), new IntPtr((click.Y << 16) | (click.X & 0xffff)));
                Check(pin.Size == PinnedImageForm.BoundsAt(size, fixture.Location, scale).Size);
                pin.SetScale(9, pin.Location);
                Check(pin.Size == PinnedImageForm.BoundsAt(size, fixture.Location, 4).Size);
                pin.SetScale(0.1, pin.Location);
                Check(pin.Size == PinnedImageForm.BoundsAt(size, fixture.Location, 0.25).Size);
                var menu = pin.ContextMenuStrip!;
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "100% 原始尺寸").PerformClick();
                Check(pin.Size == initial.Size);
                Key(pin, Keys.Escape);
                Check(pin.IsDisposed);
            });
            Test("同时贴两张截图，退出时全部关闭", () =>
            {
                for (int i = 1; i <= 2; i++)
                {
                    SelectFrom(() => Click(workspace.Capture), overlay => Key(overlay, Keys.Control | Keys.T));
                    WaitFor(() => Application.OpenForms.OfType<PinnedImageForm>().Count() == i, () => "未创建贴图");
                }
                var open = Application.OpenForms.OfType<PinnedImageForm>().ToArray();
                TrayItem("退出拾译").PerformClick(); Pump();
                Check(main.IsDisposed && open.All(pin => pin.IsDisposed));
            });
        }
        finally { File.Delete(settingsFile); File.Delete(historyFile); Directory.Delete(testFolder); }
        Test("托盘模式完整消息循环静默启动且可通过托盘退出", () =>
        {
            using var hidden = new MainForm(new AppSettings(), new TranslationService());
            using var timer = new System.Windows.Forms.Timer { Interval = 50 };
            bool visible = true, initialized = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                visible = hidden.Visible;
                initialized = hidden.IsHandleCreated && hidden.View.QuickCopy.IsEnabled;
                hidden.TrayMenu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "退出拾译").PerformClick();
            };
            timer.Start();
            Program.RunInTray(hidden);
            Check(!visible && initialized && hidden.IsDisposed);
        });
        lines.Add($"\n结果：{lines.Count(line => line.StartsWith("PASS"))} 项通过，{failed} 项失败。翻译 API 使用模拟响应，取字复制使用测试替身，未修改真实自启注册表。");
        File.WriteAllLines(file, lines, new UTF8Encoding(false)); return failed == 0 ? 0 : 1;
    }

    sealed class TranslationStub(List<(Uri Endpoint, string? Key, string Body)> requests) : HttpMessageHandler
    {
        public TestEventStream? Stream { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Add((request.RequestUri!, request.Headers.Authorization?.Parameter, await request.Content!.ReadAsStringAsync(cancellationToken)));
            if (Stream != null) return Stream.Reply();
            return new(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"模拟译文\"}}]}", Encoding.UTF8, "application/json")
            };
        }
    }
}
