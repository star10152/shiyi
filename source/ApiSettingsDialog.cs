namespace Shiyi;

internal sealed class ApiSettingsDialog : Form
{
    internal readonly ApiView View = new();
    string extraPrompt;
    string KeyText
    {
        get => View.Reveal.IsChecked == true ? View.PlainKey.Text : View.Secret.Password;
        set { View.Secret.Password = value; View.PlainKey.Text = View.Reveal.IsChecked == true ? value : ""; }
    }
    readonly AppSettings settings;
    readonly string? settingsFile;
    readonly ApiConfiguration original;
    readonly TranslationService service = new();
    CancellationTokenSource? testing;
    bool initializing = true, refreshingProfiles;
    public ApiConfiguration? Value { get; private set; }

    public ApiSettingsDialog(AppSettings settings, string? settingsFile = null)
    {
        SuspendLayout();
        this.settings = settings; this.settingsFile = settingsFile; original = settings.ApiConfiguration; extraPrompt = settings.ApiExtraPrompt ?? "";
        void Cancel() { DialogResult = DialogResult.Cancel; Close(); }
        FluentViews.Dialog(this, View, "拾译 · 翻译 API 设置", new Size(620, 590), Cancel);
        View.DeleteProfile.Click += (_, _) => DeleteProfile();
        View.SaveProfile.Click += (_, _) => SaveProfile();
        View.Address.Text = settings.ApiBaseUrl; View.Model.Text = settings.ApiModel;
        try { KeyText = SecretStore.Unprotect(settings.EncryptedApiKey); }
        catch (InvalidOperationException e) { ShowResult(e.Message, true); }
        View.Reveal.Checked += (_, _) =>
        {
            View.PlainKey.Text = View.Secret.Password;
            View.Secret.Visibility = System.Windows.Visibility.Collapsed;
            View.PlainKey.Visibility = System.Windows.Visibility.Visible;
        };
        View.Reveal.Unchecked += (_, _) =>
        {
            View.Secret.Password = View.PlainKey.Text; View.PlainKey.Clear();
            View.PlainKey.Visibility = System.Windows.Visibility.Collapsed;
            View.Secret.Visibility = System.Windows.Visibility.Visible;
        };
        View.EditPrompt.Click += (_, _) =>
        {
            BeginInvoke(() =>
            {
                try
                {
                    using var dialog = new TranslationPromptDialog(extraPrompt);
                    if (FluentViews.ShowOwnedDialog(dialog, this) != DialogResult.OK) return;
                    extraPrompt = dialog.PromptText; UpdateFields();
                    ShowResult("附加提示词已更新，点击“保存并应用”后生效；也可保存到命名配置。");
                }
                catch (Exception e) { ShowResult("无法打开附加提示词：" + e.GetBaseException().Message, true); }
            });
        };
        View.Test.Click += (_, _) => _ = FluentViews.RunOnUiAsync(View, TestAsync);
        View.Save.Click += (_, _) => Save();
        View.Cancel.Click += (_, _) => Cancel();
        View.Provider.SelectionChanged += (_, _) =>
        {
            if (!initializing && View.Provider.SelectedIndex == (int)TranslationProvider.DeepSeek)
            { View.Address.Text = "https://api.deepseek.com"; View.Model.Text = "deepseek-flash"; }
            UpdateFields();
        };
        View.Profiles.SelectionChanged += (_, _) => { if (!refreshingProfiles) LoadProfile(); };
        View.ProfileName.TextChanged += (_, _) => UpdateFields();
        View.Provider.SelectedIndex = (int)settings.Provider;
        RefreshProfiles(settings.ApiProfiles.FirstOrDefault(profile => profile.Configuration == original)?.Id);
        if (SelectedProfile is { } selected) View.ProfileName.Text = selected.Name;
        initializing = false;
        foreach (var box in new[] { View.Address, View.Model, View.PlainKey }) box.TextChanged += (_, _) => { if (testing == null) View.Result.Text = ""; };
        View.Secret.PasswordChanged += (_, _) => { if (testing == null) View.Result.Text = ""; };
        FormClosed += (_, _) => { testing?.Cancel(); service.Dispose(); };
        UpdateFields();
        ResumeLayout(true);
    }
    ApiProfile? SelectedProfile => View.Profiles.SelectedItem as ApiProfile;
    void RefreshProfiles(string? selectedId)
    {
        refreshingProfiles = true;
        try
        {
            View.Profiles.Items.Clear(); View.Profiles.Items.Add("选择已保存的配置");
            foreach (var profile in settings.ApiProfiles) View.Profiles.Items.Add(profile);
            View.Profiles.SelectedIndex = 0;
            if (selectedId != null)
                for (int i = 1; i < View.Profiles.Items.Count; i++)
                    if (View.Profiles.Items[i] is ApiProfile profile && profile.Id == selectedId) { View.Profiles.SelectedIndex = i; break; }
        }
        finally { refreshingProfiles = false; }
        UpdateFields();
    }
    void LoadProfile()
    {
        if (SelectedProfile is not { } profile) { View.ProfileName.Clear(); UpdateFields(); return; }
        bool wasInitializing = initializing; initializing = true;
        try
        {
            var config = profile.Configuration;
            View.Provider.SelectedIndex = (int)config.Provider; View.Address.Text = config.BaseUrl; View.Model.Text = config.Model;
            extraPrompt = config.ExtraPrompt ?? "";
            View.Reveal.IsChecked = false; KeyText = ""; KeyText = SecretStore.Unprotect(config.EncryptedKey);
            View.ProfileName.Text = profile.Name;
            ShowResult($"已载入“{profile.Name}”，点击“保存并应用”后使用。");
        }
        catch (InvalidOperationException e) { View.ProfileName.Text = profile.Name; ShowResult(e.Message, true); }
        finally { initializing = wasInitializing; UpdateFields(); }
    }
    void PersistProfiles(List<ApiProfile> updated)
    {
        var previous = settings.ApiProfiles;
        settings.ApiProfiles = updated;
        try { settings.Save(settingsFile); }
        catch { settings.ApiProfiles = previous; throw; }
    }
    void SaveProfile()
    {
        try
        {
            bool updating = settings.ApiProfiles.Any(profile => string.Equals(profile.Name, View.ProfileName.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            var updated = ApiProfileCatalog.Upsert(settings.ApiProfiles, View.ProfileName.Text, Draft(), out var saved);
            PersistProfiles(updated); RefreshProfiles(saved.Id); View.ProfileName.Text = saved.Name;
            ShowResult($"已{(updating ? "更新" : "保存")}“{saved.Name}”，下次可从列表载入。\n当前使用的接口不变；需要切换时点击“保存并应用”。");
        }
        catch (Exception e) { ShowResult(e.Message, true); }
    }
    void DeleteProfile()
    {
        if (SelectedProfile is not { } profile) return;
        try
        {
            PersistProfiles(settings.ApiProfiles.Where(item => item.Id != profile.Id).ToList());
            RefreshProfiles(null); View.ProfileName.Clear();
            ShowResult($"已删除“{profile.Name}”的已存配置，当前使用的接口不变。");
        }
        catch (Exception e) { ShowResult(e.Message, true); }
    }
    void ShowResult(string text, bool error = false)
    { View.Result.Text = text; View.Result.Foreground = FluentViews.Brush(View, error ? "WarnBrush" : "BrandBrush"); }
    void UpdateFields()
    {
        bool idle = testing == null;
        bool enabled = View.Provider.SelectedIndex != (int)TranslationProvider.Free && idle;
        View.Address.IsEnabled = View.Model.IsEnabled = View.Secret.IsEnabled = View.PlainKey.IsEnabled = View.Reveal.IsEnabled = View.ProfileName.IsEnabled = View.SaveProfile.IsEnabled = View.EditPrompt.IsEnabled = enabled;
        View.PromptSummary.Text = string.IsNullOrWhiteSpace(extraPrompt) ? "未添加" : $"已添加（{extraPrompt.Length} 字符）";
        View.Provider.IsEnabled = View.Save.IsEnabled = View.Test.IsEnabled = idle;
        View.Profiles.IsEnabled = idle && settings.ApiProfiles.Count > 0; View.DeleteProfile.IsEnabled = idle && SelectedProfile != null;
        View.SaveProfile.Content = settings.ApiProfiles.Any(profile => string.Equals(profile.Name, View.ProfileName.Text.Trim(), StringComparison.OrdinalIgnoreCase)) ? "更新配置" : "保存配置";
        View.Hint.Text = View.Provider.SelectedIndex == 0
            ? "使用 MyMemory 公共服务，无需密钥。\n也可选择已存配置，载入 DeepSeek 或自定义 API。"
            : "名称相同会更新已存配置。命名保存后即保留，取消仅放弃本次切换。\n密钥按当前 Windows 用户加密。测试发送一次 Hello world!，按服务商计费。";
    }
    TranslationOptions Draft()
    {
        var options = new TranslationOptions((TranslationProvider)View.Provider.SelectedIndex, View.Address.Text.Trim(), View.Model.Text.Trim(), KeyText.Trim(), extraPrompt.Trim());
        options.Validate(); return options;
    }
    static bool Matches(ApiConfiguration saved, TranslationOptions draft)
    {
        if (saved.Provider != draft.Provider || saved.BaseUrl != draft.BaseUrl || saved.Model != draft.Model || (saved.ExtraPrompt ?? "").Trim() != draft.ExtraPrompt) return false;
        try { return SecretStore.Unprotect(saved.EncryptedKey) == draft.Key; }
        catch (InvalidOperationException) { return false; }
    }
    void Save()
    {
        try
        {
            var options = Draft();
            var selected = SelectedProfile?.Configuration;
            Value = options.Provider == TranslationProvider.Free
                ? original with { Provider = TranslationProvider.Free }
                : selected != null && Matches(selected, options) ? selected
                    : new ApiConfiguration(options.Provider, options.BaseUrl, options.Model, SecretStore.Protect(options.Key), options.ExtraPrompt);
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception e) { ShowResult(e.Message, true); }
    }
    async Task TestAsync()
    {
        TranslationOptions options;
        try { options = Draft(); }
        catch (Exception e) { ShowResult(e.Message, true); return; }
        using var current = new CancellationTokenSource(); testing = current;
        UpdateFields(); View.Result.Text = "正在测试…"; View.Result.Foreground = FluentViews.Brush(View, "MutedBrush");
        try
        {
            string text = await service.TranslateAsync("Hello world!", "en|zh-CN", current.Token, options);
            string balanceNote = "";
            if (options.Provider != TranslationProvider.Free)
            {
                try
                {
                    var balance = await ApiBalance.QueryAsync(options, current.Token);
                    if (balance.Supported && !string.IsNullOrEmpty(balance.Summary)) balanceNote = " · " + balance.Summary;
                }
                catch { }
            }
            if (!IsDisposed && !current.IsCancellationRequested) ShowResult("连接成功 · " + options.DisplayName + balanceNote + "\n" + text);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!IsDisposed) ShowResult(e is HttpRequestException or OperationCanceledException ? "连接失败或超时，请检查网络和 API 地址。" : e.Message, true);
        }
        finally { testing = null; if (!IsDisposed) UpdateFields(); }
    }
}
