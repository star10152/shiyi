using WI = System.Windows.Input;
using W = System.Windows;
using WC = System.Windows.Controls;
using M = System.Windows.Media;

namespace Shiyi;

internal sealed class MainForm : Form
{
    const int TranslateHotkey = 1, CaptureHotkey = 2, ScreenshotTranslateHotkey = 3;
    readonly AppSettings settings;
    readonly TranslationService translator;
    readonly string? settingsFile;
    readonly Func<Rectangle, Bitmap> captureDesktop;
    readonly Func<Bitmap, int, Task<(string Message, bool Found)>> copyScreenshotText;
    readonly List<PinnedImageForm> pins = new();
    readonly ContextMenuStrip trayMenu = new();
    internal ContextMenuStrip TrayMenu => trayMenu;
    readonly TranslationPopup popup = new();
    internal TranslationPopup Popup => popup;
    internal readonly WorkspaceView View = new();
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem autoMenu;
    QuickCopyMonitor? monitor;
    TranslationHistory? history;
    CancellationTokenSource? speech;
    WC.Button? speakingButton;
    string? resultLanguage, popupLanguage;
    CancellationTokenSource? request;
    CancellationTokenSource? balanceRequest;
    bool exiting, capturing, readingSelection, updatingInput, configuring, started;
    int gestureVersion;
    readonly Icon appIcon;
    FormWindowState lastVisibleState = FormWindowState.Normal;

    public MainForm() : this(AppSettings.Load(), new TranslationService()) { }

    internal MainForm(AppSettings settings, TranslationService translator, string? settingsFile = null,
        Func<Rectangle, Bitmap>? captureDesktop = null, AutoStart? autoStart = null,
        Func<Bitmap, int, Task<(string Message, bool Found)>>? copyScreenshotText = null)
    {
        this.settings = settings; this.translator = translator; this.settingsFile = settingsFile;
        this.captureDesktop = captureDesktop ?? ScreenCapture.CaptureDesktop;
        this.copyScreenshotText = copyScreenshotText ?? ((image, direction) => ScreenshotOcr.CopyTextAsync(image, direction));
        autoStart ??= AutoStart.ForCurrentUser();
        SuspendLayout();
        Text = "拾译 · 快捷翻译与截图"; Font = Theme.Font(); BackColor = Theme.Background;
        AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(1120, 800); MinimumSize = new Size(830, 630); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
        appIcon = CreateIcon(); Icon = appIcon;
        BuildUi();
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) lastVisibleState = WindowState; };
        TopMost = settings.MainTopMost; UpdatePinButton(); popup.Pinned = settings.PopupPinned;
        popup.PinnedChanged += () => { settings.PopupPinned = popup.Pinned; SaveSettings(); };
        RefreshProviderSummary();
        var menu = trayMenu; menu.Items.Add("打开拾译", null, (_, _) => OpenMain());
        autoMenu = new ToolStripMenuItem("双击 Ctrl+C 翻译") { Checked = settings.QuickCopyTranslation, CheckOnClick = true };
        autoMenu.Click += (_, _) => View.QuickCopy.IsChecked = autoMenu.Checked; menu.Items.Add(autoMenu);
        menu.Items.Add("框选截图", null, (_, _) => RunOnUi(() => CaptureAsync()));
        menu.Items.Add("截图翻译", null, (_, _) => RunOnUi(() => CaptureAsync(CaptureAction.Translate)));
        menu.Items.Add("截图取字", null, (_, _) => RunOnUi(() => CaptureAsync(CaptureAction.CopyText)));
        var startMenu = new ToolStripMenuItem("开机自启");
        menu.Items.Add(startMenu);
        menu.Opening += (_, _) =>
        {
            try { startMenu.Checked = autoStart.Enabled; startMenu.Enabled = true; }
            catch (Exception e)
            {
                startMenu.Checked = false; startMenu.Enabled = false;
                ReportStatus("无法读取开机自启状态：" + e.GetBaseException().Message, true);
            }
        };
        startMenu.Click += (_, _) =>
        {
            try
            {
                autoStart.Enabled = !autoStart.Enabled;
                startMenu.Checked = autoStart.Enabled;
                Status(startMenu.Checked ? "已开启开机自启，将静默驻留托盘。" : "已关闭开机自启。");
            }
            catch (Exception e) { ReportStatus("开机自启设置失败：" + e.GetBaseException().Message, true); }
        };
        menu.Items.Add("翻译历史", null, (_, _) => { OpenMain(); ShowHistory(); });
        menu.Items.Add("翻译 API 设置", null, (_, _) => { OpenMain(); ConfigureApi(); }); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出拾译", null, (_, _) => { exiting = true; Close(); });
        tray = new NotifyIcon { Icon = appIcon, Text = "拾译 · 快捷翻译 / 截图", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => OpenMain(); popup.OpenMain += OpenMain;
        Shown += (_, _) => { FitToScreen(); View.Input.Focus(); StartBackgroundServices(); };
        DpiChanged += (_, _) => { if (IsHandleCreated) BeginInvoke(() => { if (!IsDisposed) FitToScreen(); }); };
        FormClosing += (_, e) =>
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            { e.Cancel = true; Hide(); popup.Hide(); tray.ShowBalloonTip(1800, "拾译仍在运行", "可双击 Ctrl+C 快速翻译，右键托盘图标可退出。", ToolTipIcon.Info); }
        };
        FormClosed += (_, _) =>
        {
            request?.Cancel(); CancelBalance(); StopSpeech(); monitor?.Dispose();
            foreach (var pin in pins.ToArray()) pin.Close();
            tray.Visible = false; tray.Dispose(); trayMenu.Dispose(); popup.Dispose(); translator.Dispose(); appIcon.Dispose();
        };
        ResumeLayout(true);
    }

    internal void StartInTray()
    {
        _ = Handle;
        StartBackgroundServices();
    }

    void StartBackgroundServices()
    {
        if (started) return;
        started = true;
        monitor = new QuickCopyMonitor { Enabled = settings.QuickCopyTranslation };
        monitor.DoubleCopied += (point, foreground, sequence) => RunOnUi(() => TranslateCopiedTextAsync(point, foreground, sequence));
        monitor.MousePressed += point =>
        {
            if (popup.Visible && IsHandleCreated && !IsDisposed)
                BeginInvoke(() => popup.DismissForOutsideClick(point));
        };
        View.QuickCopy.IsEnabled = autoMenu.Enabled = monitor.KeyboardAvailable;
        RegisterShortcuts();
        if (settings.Provider != TranslationProvider.Free) RunOnUi(() => RefreshBalanceAsync(false));
        if (!monitor.KeyboardAvailable) Status("双击 Ctrl+C 暂时不可用，可使用翻译快捷键。", true);
    }

    void BuildUi()
    {
        FluentViews.Mount(this, View);
        View.QuickCopy.IsChecked = settings.QuickCopyTranslation;
        View.HideOnCapture.IsChecked = settings.HideMainOnCapture;
        View.Direction.SelectedIndex = settings.LanguageMode;
        View.TranslateNav.Click += (_, _) => View.Input.Focus();
        View.Capture.Click += (_, _) => RunOnUi(() => CaptureAsync());
        View.ScreenshotTranslate.Click += (_, _) => RunOnUi(() => CaptureAsync(CaptureAction.Translate));
        View.History.Click += (_, _) => BeginInvoke(ShowHistory);
        View.Api.Click += (_, _) => BeginInvoke(ConfigureApi);
        View.BalanceButton.Click += (_, _) => RunOnUi(() => RefreshBalanceAsync(true));
        foreach (var button in new[] { View.Shortcuts, View.TranslateTag, View.CaptureTag, View.ScreenshotTranslateTag })
            button.Click += (_, _) => BeginInvoke(ConfigureShortcuts);
        View.Pin.Click += (_, _) => { TopMost = !TopMost; settings.MainTopMost = TopMost; UpdatePinButton(); SaveSettings(); };
        void HideOnCaptureChanged(object sender, System.Windows.RoutedEventArgs e)
        {
            settings.HideMainOnCapture = View.HideOnCapture.IsChecked == true; SaveSettings();
            Status(settings.HideMainOnCapture ? "截图时隐藏主窗口，结束后恢复。" : "截图时保留主窗口，可以将它截入图片。");
        }
        View.HideOnCapture.Checked += HideOnCaptureChanged;
        View.HideOnCapture.Unchecked += HideOnCaptureChanged;
        void QuickCopyChanged(object sender, W.RoutedEventArgs e)
        {
            settings.QuickCopyTranslation = View.QuickCopy.IsChecked == true;
            if (monitor != null) monitor.Enabled = settings.QuickCopyTranslation;
            autoMenu.Checked = settings.QuickCopyTranslation;
            gestureVersion++;
            if (started) RegisterShortcuts();
            SaveSettings();
            Status(settings.QuickCopyTranslation ? "已开启双击 Ctrl+C 翻译。" : "双击 Ctrl+C 翻译已暂停，翻译快捷键仍可使用。");
        }
        View.QuickCopy.Checked += QuickCopyChanged;
        View.QuickCopy.Unchecked += QuickCopyChanged;
        View.Direction.SelectionChanged += (_, _) =>
        {
            if (updatingInput || View.Direction.SelectedIndex < 0) return;
            settings.LanguageMode = View.Direction.SelectedIndex;
            gestureVersion++;
            CancelTranslation();
            View.Output.Clear();
            popup.Hide();
            SaveSettings();
        };
        View.Input.TextChanged += (_, _) =>
        {
            View.Count.Text = $"{View.Input.Text.Length} / {TranslationService.MaxTextLength}";
            StopSpeech(View.SpeakSource);
            View.SpeakSource.IsEnabled = !string.IsNullOrWhiteSpace(View.Input.Text);
            if (!updatingInput)
            {
                gestureVersion++;
                CancelTranslation();
                View.Output.Clear();
            }
        };
        View.Output.TextChanged += (_, _) =>
        {
            StopSpeech(View.SpeakResult);
            UpdateResultActions();
            View.CopyLabel.Text = "复制译文";
        };
        View.Translate.Click += (_, _) => RunOnUi(() => TranslateAsync(View.Input.Text, false, Point.Empty));
        View.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != WI.Key.Enter || !WI.Keyboard.Modifiers.HasFlag(WI.ModifierKeys.Control)) return;
            e.Handled = true;
            RunOnUi(() => TranslateAsync(View.Input.Text, false, Point.Empty));
        };
        View.Clear.Click += (_, _) =>
        {
            gestureVersion++;
            CancelTranslation();
            StopSpeech();
            View.Input.Clear();
            View.Output.Clear();
            popup.Hide();
            View.Input.Focus();
            Status("已清空");
        };
        View.SpeakSource.Click += (_, _) => RunOnUi(() => SpeakAsync(View.SpeakSource, View.SpeakSourceIcon,
            "朗读原文", View.Input.Text, TranslationDirections.All[settings.LanguageMode].Source, false));
        View.SpeakResult.Click += (_, _) => RunOnUi(() => SpeakAsync(View.SpeakResult, View.SpeakResultIcon,
            "朗读译文", View.Output.Text, resultLanguage, false));
        popup.View.Speak.Click += (_, _) => RunOnUi(() => SpeakAsync(popup.View.Speak, popup.View.SpeakIcon,
            "朗读快捷译文", popup.View.Result.Text, popupLanguage, true));
        popup.View.Result.TextChanged += (_, _) => StopSpeech(popup.View.Speak);
        popup.VisibleChanged += (_, _) => { if (!popup.Visible) StopSpeech(popup.View.Speak); };
        View.Copy.Click += (_, _) => RunOnUi(async () =>
        {
            try { await ClipboardService.RetryAsync(() => Clipboard.SetText(View.Output.Text)); View.CopyLabel.Text = "已复制"; Status("译文已复制，可以直接粘贴。"); }
            catch (Exception e) { Status("复制失败：" + e.Message, true); }
        });
    }

    void RunOnUi(Func<Task> action)
    {
        _ = FluentViews.RunOnUiAsync(View, async () =>
        {
            if (IsDisposed) return;
            try { await action(); }
            catch (Exception e) { if (!IsDisposed) Status("操作未完成：" + e.GetBaseException().Message, true); }
        });
    }
    void FitToScreen()
    {
        var area = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Bounds = WindowSizing.Fit(Size, Location, area, 0);
    }
    internal async Task TranslateCopiedTextAsync(Point point, IntPtr foreground, uint sequence)
    {
        int version = ++gestureVersion;
        bool IsCurrent() => version == gestureVersion && monitor?.Enabled == true && !capturing && !readingSelection && !configuring;
        if (!IsCurrent()) return;
        string text = await ClipboardService.ReadCopiedTextAsync(foreground, sequence, IsCurrent);
        if (!IsCurrent() || foreground != Native.GetForegroundWindow()) return;
        if (text.Length == 0)
        {
            Status("剪贴板中没有新复制的文字。", true);
            return;
        }
        await TranslateAsync(text, true, point);
    }

    void UpdateResultActions()
    {
        View.Copy.IsEnabled = View.SpeakResult.IsEnabled = request == null && !string.IsNullOrWhiteSpace(View.Output.Text);
    }

    void SetTranslationLoading(bool loading)
    {
        View.ResultProgress.Visibility = loading ? W.Visibility.Visible : W.Visibility.Collapsed;
        UpdateResultActions();
    }

    void CancelTranslation(bool replacePopup = false)
    {
        if (request == null) return;
        var pending = request;
        request = null;
        pending.Cancel();
        if (!replacePopup) popup.CancelTranslation();
        View.Output.Clear();
        SetTranslationLoading(false);
    }

    async Task TranslateAsync(string text, bool showPopup, Point point, string notice = "")
    {
        text = text.Trim();
        if (text.Length == 0) { Status("请先输入或选中文字。", true); return; }
        gestureVersion++;
        CancelTranslation(replacePopup: showPopup);
        var current = new CancellationTokenSource();
        request = current;
        try
        {
            if (showPopup) popup.Loading(text, point);
            if (View.Input.Text != text)
            {
                updatingInput = true;
                try { View.Input.Text = text; } finally { updatingInput = false; }
            }
            View.Output.Clear();
            resultLanguage = null;
            SetTranslationLoading(true);
            Status(("正在翻译… " + notice).TrimEnd());
            var options = TranslationOptions.FromSettings(settings);
            int direction = settings.LanguageMode;
            string pair = TranslationService.PairFor(text, direction);
            var updates = new Progress<string>(piece =>
            {
                if (request != current || current.IsCancellationRequested || IsDisposed) return;
                View.Output.AppendText(piece);
                if (showPopup) popup.AppendTranslation(piece);
            });
            string result = await translator.TranslateAsync(text, pair, current.Token, options, ((IProgress<string>)updates).Report);
            if (request != current || current.IsCancellationRequested) return;
            resultLanguage = TranslationDirections.Target(pair);
            View.Output.Text = result;
            if (showPopup && popup.Visible)
            {
                popupLanguage = resultLanguage;
                popup.Complete(result);
            }
            if (!showPopup) GrowForTranslation();
            try
            {
                GetHistory().Add(new TranslationHistoryEntry(DateTimeOffset.Now, text, result, direction, EngineName(options.Provider)));
                Status(($"翻译完成 · {options.DisplayName}  " + notice).TrimEnd());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Status(("翻译完成，暂时无法保存历史记录。 " + notice).TrimEnd(), true);
            }
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (request != current || current.IsCancellationRequested) return;
            View.Output.Clear();
            string message = e is HttpRequestException or IOException or OperationCanceledException ? "网络连接失败或超时，请检查网络后重试。" : e.Message;
            Status((message + "  " + notice).TrimEnd(), true);
            if (showPopup && popup.Visible) popup.Complete(message, true);
        }
        finally
        {
            if (request == current)
            {
                request = null;
                if (!IsDisposed) SetTranslationLoading(false);
            }
            current.Dispose();
        }
    }

    void StopSpeech(WC.Button? button = null)
    {
        if (button != null && speakingButton != button) return;
        speech?.Cancel();
        speech = null;
        speakingButton = null;
        FluentViews.SpeechButton(View.SpeakSource, View.SpeakSourceIcon, "朗读原文", false);
        FluentViews.SpeechButton(View.SpeakResult, View.SpeakResultIcon, "朗读译文", false);
        FluentViews.SpeechButton(popup.View.Speak, popup.View.SpeakIcon, "朗读快捷译文", false);
    }

    async Task SpeakAsync(WC.Button button, WC.TextBlock icon, string label, string text, string? language, bool inPopup)
    {
        if (speakingButton == button) { StopSpeech(); return; }
        if (string.IsNullOrWhiteSpace(text)) return;
        StopSpeech();
        using var current = new CancellationTokenSource();
        speech = current;
        speakingButton = button;
        FluentViews.SpeechButton(button, icon, label, true);
        if (inPopup) popup.View.Status.Text = "";
        try { await SpeechPlayback.SpeakAsync(text, language, current.Token); }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (speech != current) return;
            string message = e is InvalidOperationException && e.Message.StartsWith("未安装", StringComparison.Ordinal)
                ? e.Message : "朗读暂时不可用，请检查 Windows 语音和音频设备。";
            if (inPopup) popup.View.Status.Text = message;
            Status(message, true);
        }
        finally { if (speech == current) StopSpeech(); }
    }

    TranslationHistory GetHistory() => history ??= new TranslationHistory(Path.Combine(
        settingsFile == null ? AppSettings.Folder : Path.GetDirectoryName(Path.GetFullPath(settingsFile))!, "history.json"));

    void ShowHistory()
    {
        if (configuring || capturing) return;
        configuring = true;
        gestureVersion++;
        popup.Hide();
        try
        {
            using var dialog = new HistoryDialog(GetHistory());
            if (FluentViews.ShowOwnedDialog(dialog, this) != DialogResult.OK || dialog.Selected is not { } entry) return;
            CancelTranslation();
            StopSpeech();
            updatingInput = true;
            try
            {
                settings.LanguageMode = TranslationDirections.Normalize(entry.Direction);
                View.Direction.SelectedIndex = settings.LanguageMode;
                View.Input.Text = entry.Source;
                View.Output.Text = entry.Translation;
                resultLanguage = TranslationDirections.Target(TranslationService.PairFor(entry.Source, settings.LanguageMode));
            }
            finally { updatingInput = false; }
            SaveSettings();
            Status("已回填历史译文。");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Status("暂时无法读取翻译历史。", true); }
        finally { configuring = false; }
    }

    internal async Task TranslateSelectionAsync(IntPtr target, Point point)
    {
        if (capturing || readingSelection || configuring) return;
        readingSelection = true; gestureVersion++;
        string? text;
        try
        {
            if (target == Handle)
            {
                text = View.Input.SelectedText;
                if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("请在原文栏选中文字，或点击“翻译”翻译全文。");
            }
            else
            {
                var selection = await SelectionReader.ReadAsync(target);
                if (selection.Protected) throw new InvalidOperationException("密码输入框中的内容无法取词。");
                text = selection.Text;
                if (string.IsNullOrWhiteSpace(text)) text = await ClipboardService.ReadSelectionAsync(settings.TranslateKey, target);
                if (target != Native.GetForegroundWindow()) return;
            }
        }
        catch (Exception e)
        {
            Status(e.Message, true);
            if (!configuring && !capturing)
            {
                try { popup.Loading("快捷翻译提示", point); popup.Complete(e.Message, true); }
                catch (Exception popupError) { Status("无法显示译文浮窗：" + popupError.GetBaseException().Message, true); }
            }
            return;
        }
        finally { readingSelection = false; }
        if (!capturing && !configuring) await TranslateAsync(text, true, point);
    }
    async Task CaptureAsync(CaptureAction action = CaptureAction.CopyImage)
    {
        if (capturing || readingSelection || configuring) return;
        capturing = true; gestureVersion++;
        if (action == CaptureAction.Translate) CancelTranslation();
        View.SetCaptureMode(true, action == CaptureAction.Translate);
        bool keepPopup = popup.Pinned && popup.Visible;
        if (!keepPopup) popup.Hide();
        bool restore = settings.HideMainOnCapture && Visible && WindowState != FormWindowState.Minimized;
        if (restore) Hide();
        (string Text, string Notice)? recognition = null;
        PinnedImageForm? newPin = null;
        try
        {
            await Task.Delay(180);
            if (IsDisposed) return;
            var bounds = SystemInformation.VirtualScreen;
            using var desktop = captureDesktop(bounds);
            using var overlay = new ScreenCapture(desktop, bounds, keepPopup ? popup.Handle : IntPtr.Zero,
                Visible && WindowState != FormWindowState.Minimized ? Handle : IntPtr.Zero, action);
            var result = overlay.ShowDialog();
            using var image = overlay.Result;
            if (result != DialogResult.OK) { Status("已取消截图。"); return; }

            action = overlay.Action;
            switch (action)
            {
                case CaptureAction.Translate:
                    OpenMain();
                    Status("正在本机识别截图文字…");
                    int direction = settings.LanguageMode;
                    recognition = await Task.Run(() => ScreenshotOcr.ReadAsync(image!, direction));
                    break;
                case CaptureAction.CopyText:
                    Status("正在本机识别截图文字…");
                    var copied = await copyScreenshotText(image!, settings.LanguageMode);
                    if (!IsDisposed) ReportStatus(copied.Message, !copied.Found);
                    break;
                case CaptureAction.Pin:
                    newPin = new PinnedImageForm(image!, overlay.ScreenLocation);
                    Status($"已贴图 · {image!.Width} × {image.Height} px");
                    break;
                case CaptureAction.Save:
                    ReportStatus("截图已保存：" + overlay.SavedPath);
                    break;
                case CaptureAction.CopyImage:
                    await ClipboardService.RetryAsync(() => Clipboard.SetImage(image!));
                    if (IsDisposed) return;
                    Status($"截图已复制 · {image!.Width} × {image.Height} px");
                    tray.ShowBalloonTip(1300, "截图已复制", $"{image.Width} × {image.Height} 像素，按 Ctrl + V 粘贴。", ToolTipIcon.Info);
                    break;
            }
        }
        catch (Exception e)
        {
            if (IsDisposed) return;
            string message = e.GetBaseException().Message;
            if (action == CaptureAction.Translate)
            {
                OpenMain();
                Status("截图识别未完成：" + message, true);
            }
            else ReportStatus((action == CaptureAction.CopyText ? "截图取字未完成：" : "截图未完成：") + message, true);
        }
        finally
        {
            capturing = false;
            if (!IsDisposed)
            {
                View.SetCaptureMode(false);
                if (restore) OpenMain();
                if (keepPopup && popup.Visible) Native.SetWindowPos(popup.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
            }
        }
        if (newPin != null) ShowPin(newPin);
        if (!IsDisposed && recognition is { } recognized)
        {
            if (recognized.Text.Length > 0) await TranslateAsync(recognized.Text, false, Point.Empty, recognized.Notice);
            else Status(("截图中未识别到文字。 " + recognized.Notice).TrimEnd(), true);
        }
    }

    void ShowPin(PinnedImageForm pin)
    {
        pin.FormClosed += (_, _) => pins.Remove(pin);
        pins.Add(pin);
        try { pin.Show(); }
        catch { pins.Remove(pin); pin.Dispose(); throw; }
    }

    void ReportStatus(string message, bool error = false)
    {
        Status(message, error);
        if (!Visible || WindowState == FormWindowState.Minimized)
            tray.ShowBalloonTip(1800, "拾译", message, error ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    void RegisterShortcuts()
    {
        UnregisterShortcuts();
        var shortcuts = settings.Shortcuts;
        var unavailable = new List<string>();
        void Register(int id, GlobalShortcut shortcut, System.Windows.Controls.Button tag, string title)
        {
            bool reservedForCopy = monitor?.Enabled == true && shortcut == new GlobalShortcut(Native.MOD_CONTROL, Keys.C);
            bool registered = !reservedForCopy && Native.RegisterHotKey(Handle, id, shortcut.Modifiers | Native.MOD_NOREPEAT, (uint)shortcut.Key);
            View.ShortcutTag(tag, title, shortcut.ToString(), registered);
            if (!registered) unavailable.Add($"{title} {shortcut}");
        }
        Register(TranslateHotkey, shortcuts.Translate, View.TranslateTag, "翻译");
        Register(CaptureHotkey, shortcuts.Capture, View.CaptureTag, "截图");
        Register(ScreenshotTranslateHotkey, shortcuts.ScreenshotTranslate, View.ScreenshotTranslateTag, "截图翻译");
        View.ShortcutWarning.Visibility = unavailable.Count == 0 ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        if (unavailable.Count > 0) Status($"快捷键注册失败 · {string.Join("、", unavailable)}。请在设置快捷键中更换。", true);
    }

    void UnregisterShortcuts()
    {
        Native.UnregisterHotKey(Handle, TranslateHotkey);
        Native.UnregisterHotKey(Handle, CaptureHotkey);
        Native.UnregisterHotKey(Handle, ScreenshotTranslateHotkey);
    }

    void ConfigureShortcuts()
    {
        if (configuring || capturing) return;
        configuring = true; gestureVersion++; popup.Hide();
        try
        {
            using var dialog = new ShortcutDialog(settings);
            if (FluentViews.ShowOwnedDialog(dialog, this) != DialogResult.OK) return;
            var previous = settings.Shortcuts;
            settings.Shortcuts = dialog.Value;
            try { settings.Save(settingsFile); }
            catch { settings.Shortcuts = previous; throw; }
            Status("快捷键已保存。");
            RegisterShortcuts();
        }
        catch (Exception e) { Status("快捷键设置未完成：" + e.GetBaseException().Message, true); }
        finally { configuring = false; }
    }
    static string EngineName(TranslationProvider provider) => provider == TranslationProvider.Free ? "免费翻译" : TranslationOptions.ProviderName(provider);
    void RefreshProviderSummary()
    {
        string name = TranslationOptions.ProviderName(settings.Provider);
        View.EngineBadge.Text = "● " + EngineName(settings.Provider);
        View.Privacy.Text = $"截图仅在本机处理，图片不上传。翻译文字（含 OCR 结果）发送至 {name}。";
        if (settings.Provider == TranslationProvider.Free)
        {
            CancelBalance();
            View.BalanceButton.Visibility = W.Visibility.Collapsed;
            View.BalanceText.Text = "";
        }
        else if (started)
        {
            RunOnUi(() => RefreshBalanceAsync(false));
        }
    }
    void CancelBalance()
    {
        var previous = balanceRequest;
        balanceRequest = null;
        if (previous != null) { try { previous.Cancel(); } catch { } previous.Dispose(); }
    }
    async Task RefreshBalanceAsync(bool userInitiated)
    {
        if (settings.Provider == TranslationProvider.Free)
        {
            View.BalanceButton.Visibility = W.Visibility.Collapsed;
            return;
        }
        CancelBalance();
        var current = new CancellationTokenSource();
        balanceRequest = current;
        if (userInitiated)
        {
            View.BalanceText.Text = "查询中…";
            View.BalanceButton.Visibility = W.Visibility.Visible;
        }
        try
        {
            var options = TranslationOptions.FromSettings(settings);
            var result = await ApiBalance.QueryAsync(options, current.Token);
            if (IsDisposed || current.IsCancellationRequested) return;
            if (result.Supported)
            {
                View.BalanceText.Text = result.Summary;
                View.BalanceButton.ToolTip = result.Detail;
                View.BalanceButton.Visibility = W.Visibility.Visible;
                if (userInitiated) Status("已更新 API " + result.Summary + "。");
            }
            else
            {
                View.BalanceButton.Visibility = W.Visibility.Collapsed;
                if (userInitiated) Status("当前服务未提供余额查询接口。");
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (IsDisposed || current.IsCancellationRequested) return;
            if (userInitiated)
            {
                View.BalanceText.Text = "余额查询失败";
                View.BalanceButton.Visibility = W.Visibility.Visible;
                Status("API 余额查询失败：" + e.GetBaseException().Message, true);
            }
        }
        finally
        {
            if (ReferenceEquals(balanceRequest, current)) balanceRequest = null;
            current.Dispose();
        }
    }
    void ConfigureApi()
    {
        if (configuring || capturing) return;
        configuring = true; gestureVersion++; CancelTranslation(); popup.Hide();
        try
        {
            using var dialog = new ApiSettingsDialog(settings, settingsFile);
            if (FluentViews.ShowOwnedDialog(dialog, this) != DialogResult.OK || dialog.Value == null) return;
            var previous = settings.ApiConfiguration;
            settings.ApplyApi(dialog.Value);
            try { settings.Save(settingsFile); }
            catch { settings.ApplyApi(previous); throw; }
            View.Output.Clear(); View.Copy.IsEnabled = false; RefreshProviderSummary(); Status("翻译 API 配置已保存。");
        }
        catch (Exception e) { Status("API 设置未完成：" + e.GetBaseException().Message, true); }
        finally { configuring = false; }
    }
    void SaveSettings() { try { settings.Save(settingsFile); } catch (Exception e) { Status("设置保存失败：" + e.Message, true); } }
    void UpdatePinButton()
    {
        View.PinLabel.Text = TopMost ? "已置顶" : "置顶";
        View.Pin.IsChecked = TopMost;
    }
    void GrowForTranslation()
    {
        if (!Visible || WindowState != FormWindowState.Normal || View.Output.Text.Length == 0) return;
        PerformLayout();
        int extra = FluentViews.OverflowPixels(View.Output, DeviceDpi);
        if (extra <= 0) return;
        var area = Screen.FromControl(this).WorkingArea;
        int height = Math.Min(area.Height, Height + extra);
        if (height <= Height) return;
        SetBounds(Left, Math.Clamp(Top, area.Top, area.Bottom - height), Width, height);
    }
    void Status(string text, bool error = false)
    {
        View.StatusText.Text = text;
        View.StatusText.Foreground = FluentViews.Brush(View, error ? "WarnBrush" : "MutedBrush");
        View.StatusBadge.Background = error ? FluentViews.Brush(View, "WarnFillBrush") : M.Brushes.Transparent;
    }
    public void OpenMain()
    {
        if (!Visible || WindowState == FormWindowState.Minimized) WindowTransition.Run(this, () =>
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = lastVisibleState;
        });
        GrowForTranslation();
        Activate(); Native.SetForegroundWindow(Handle);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY)
        {
            switch ((int)m.WParam)
            {
                case TranslateHotkey:
                    var target = Native.GetForegroundWindow();
                    var point = Native.CursorPoint();
                    RunOnUi(() => TranslateSelectionAsync(target, point));
                    break;
                case CaptureHotkey: RunOnUi(() => CaptureAsync()); break;
                case ScreenshotTranslateHotkey: RunOnUi(() => CaptureAsync(CaptureAction.Translate)); break;
            }
        }
        else if (m.Msg == Native.ShowMessage) OpenMain();
        base.WndProc(ref m);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (started) RegisterShortcuts();
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (started && IsHandleCreated) UnregisterShortcuts();
        base.OnHandleDestroyed(e);
    }
    static Icon CreateIcon()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("Shiyi.Assets.Shiyi.ico")
            ?? throw new InvalidOperationException("缺少应用图标资源。");
        using var icon = new Icon(stream, new Size(64, 64));
        return (Icon)icon.Clone();
    }
}
