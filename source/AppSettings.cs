using System.Text;
using System.Text.Json;

namespace Shiyi;

internal sealed class AppSettings
{
    public bool QuickCopyTranslation { get; set; } = true;
    public bool MainTopMost { get; set; }
    public bool PopupPinned { get; set; }
    public bool HideMainOnCapture { get; set; } = true;
    public uint TranslateModifiers { get; set; } = Native.MOD_ALT;
    public Keys TranslateKey { get; set; } = Keys.Q;
    public uint CaptureModifiers { get; set; } = Native.MOD_ALT;
    public Keys CaptureKey { get; set; } = Keys.S;
    public uint ScreenshotTranslateModifiers { get; set; } = Native.MOD_ALT;
    public Keys ScreenshotTranslateKey { get; set; } = Keys.W;
    public int LanguageMode { get; set; }
    public TranslationProvider Provider { get; set; }
    public string ApiBaseUrl { get; set; } = "https://api.deepseek.com";
    public string ApiModel { get; set; } = "deepseek-flash";
    public string EncryptedApiKey { get; set; } = "";
    public string ApiExtraPrompt { get; set; } = "";
    public List<ApiProfile> ApiProfiles { get; set; } = new();
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"));
    public static string Folder => IsPortable ? Path.Combine(AppContext.BaseDirectory, "UserData") : LegacyFolder;
    public static string LegacyFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Shiyi");
    public static AppSettings Load(string? file = null)
    {
        try
        {
            if (file == null && IsPortable && !File.Exists(Path.Combine(Folder, "settings.json")) && File.Exists(Path.Combine(LegacyFolder, "settings.json")))
            { Directory.CreateDirectory(Folder); File.Copy(Path.Combine(LegacyFolder, "settings.json"), Path.Combine(Folder, "settings.json"), false); }
            using var json = JsonDocument.Parse(File.ReadAllText(file ?? Path.Combine(Folder, "settings.json"), Encoding.UTF8));
            var settings = json.RootElement.Deserialize<AppSettings>() ?? new();
            if (json.RootElement.ValueKind == JsonValueKind.Object
                && !json.RootElement.TryGetProperty(nameof(QuickCopyTranslation), out _)
                && json.RootElement.TryGetProperty("AutoSelection", out var previous)
                && previous.ValueKind is JsonValueKind.True or JsonValueKind.False)
                settings.QuickCopyTranslation = previous.GetBoolean();
            settings.Shortcuts = settings.Shortcuts.WithDefaultsForInvalidKeys();
            settings.LanguageMode = TranslationDirections.Normalize(settings.LanguageMode);
            if (!Enum.IsDefined(settings.Provider)) settings.Provider = TranslationProvider.Free;
            settings.ApiBaseUrl ??= "https://api.deepseek.com";
            settings.ApiModel ??= "deepseek-flash";
            settings.EncryptedApiKey ??= "";
            settings.ApiExtraPrompt ??= "";
            settings.ApiProfiles = (settings.ApiProfiles ?? new()).Where(profile => profile != null
                && !string.IsNullOrWhiteSpace(profile.Id) && !string.IsNullOrWhiteSpace(profile.Name)
                && profile.Name.Length <= 40 && !profile.Name.Any(char.IsControl)
                && profile.Configuration != null && profile.Configuration.Provider is TranslationProvider.DeepSeek or TranslationProvider.Custom
                && profile.Configuration.BaseUrl != null && profile.Configuration.Model != null && profile.Configuration.EncryptedKey != null)
                .Select(profile => profile with { Configuration = profile.Configuration with { ExtraPrompt = profile.Configuration.ExtraPrompt ?? "" } })
                .DistinctBy(profile => profile.Id).DistinctBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return settings;
        }
        catch { return new(); }
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public ApiConfiguration ApiConfiguration => new(Provider, ApiBaseUrl, ApiModel, EncryptedApiKey, ApiExtraPrompt);
    [System.Text.Json.Serialization.JsonIgnore]
    public ShortcutSettings Shortcuts
    {
        get => new(new(TranslateModifiers, TranslateKey), new(CaptureModifiers, CaptureKey), new(ScreenshotTranslateModifiers, ScreenshotTranslateKey));
        set
        {
            (TranslateModifiers, TranslateKey) = value.Translate;
            (CaptureModifiers, CaptureKey) = value.Capture;
            (ScreenshotTranslateModifiers, ScreenshotTranslateKey) = value.ScreenshotTranslate;
        }
    }
    public void ApplyApi(ApiConfiguration value)
    { Provider = value.Provider; ApiBaseUrl = value.BaseUrl; ApiModel = value.Model; EncryptedApiKey = value.EncryptedKey; ApiExtraPrompt = value.ExtraPrompt ?? ""; }
    public static bool ValidKey(Keys key) => key is >= Keys.A and <= Keys.Z or >= Keys.F1 and <= Keys.F12;
    public void Save(string? file = null)
    {
        file = Path.GetFullPath(file ?? Path.Combine(Folder, "settings.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        File.Move(file + ".tmp", file, true);
    }
}

internal readonly record struct GlobalShortcut(uint Modifiers, Keys Key)
{
    public override string ToString() => ((Modifiers & Native.MOD_CONTROL) != 0 ? "Ctrl + " : "")
        + ((Modifiers & Native.MOD_ALT) != 0 ? "Alt + " : "") + ((Modifiers & Native.MOD_SHIFT) != 0 ? "Shift + " : "") + Key;
    public GlobalShortcut WithDefault(Keys defaultKey) => AppSettings.ValidKey(Key) && Modifiers is >= 1 and <= 7
        ? this : new(Native.MOD_ALT, defaultKey);
}

internal readonly record struct ShortcutSettings(GlobalShortcut Translate, GlobalShortcut Capture, GlobalShortcut ScreenshotTranslate)
{
    public bool HasDuplicates => Translate == Capture || Translate == ScreenshotTranslate || Capture == ScreenshotTranslate;
    public ShortcutSettings WithDefaultsForInvalidKeys() => new(Translate.WithDefault(Keys.Q), Capture.WithDefault(Keys.S), ScreenshotTranslate.WithDefault(Keys.W));
}

internal sealed class ShortcutDialog : Form
{
    internal readonly ShortcutView View = new();
    static readonly uint[] Mods = { 1, 3, 6, 5, 2, 7 };
    static GlobalShortcut Read(System.Windows.Controls.ComboBox modifiers, System.Windows.Controls.ComboBox key) =>
        new(Mods[modifiers.SelectedIndex], (Keys)key.SelectedItem);
    public ShortcutSettings Value => new(Read(View.TranslateMod, View.TranslateKey), Read(View.CaptureMod, View.CaptureKey), Read(View.ScreenshotTranslateMod, View.ScreenshotTranslateKey));
    public ShortcutDialog(AppSettings settings)
    {
        FluentViews.Dialog(this, View, "设置快捷键", new Size(420, 258), () => { DialogResult = DialogResult.Cancel; Close(); });
        Fill(View.TranslateMod, View.TranslateKey, settings.TranslateModifiers, settings.TranslateKey);
        Fill(View.CaptureMod, View.CaptureKey, settings.CaptureModifiers, settings.CaptureKey);
        Fill(View.ScreenshotTranslateMod, View.ScreenshotTranslateKey, settings.ScreenshotTranslateModifiers, settings.ScreenshotTranslateKey);
        var fields = new[] { View.TranslateMod, View.TranslateKey, View.CaptureMod, View.CaptureKey, View.ScreenshotTranslateMod, View.ScreenshotTranslateKey };
        void Save()
        {
            if (Value.HasDuplicates) { MessageBox.Show(this, "三个快捷键不能重复，请更换其中一个。", "拾译"); return; }
            DialogResult = DialogResult.OK; Close();
        }
        View.Save.Click += (_, _) => Save();
        View.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && fields.All(field => !field.IsDropDownOpen))
            { e.Handled = true; Save(); }
        };
    }
    static void Fill(System.Windows.Controls.ComboBox modifiers, System.Windows.Controls.ComboBox key, uint currentMod, Keys currentKey)
    {
        modifiers.ItemsSource = new[] { "Alt", "Ctrl + Alt", "Ctrl + Shift", "Alt + Shift", "Ctrl", "Ctrl + Alt + Shift" };
        key.ItemsSource = Enumerable.Range((int)Keys.A, 26).Concat(Enumerable.Range((int)Keys.F1, 12)).Select(k => (Keys)k).ToArray();
        modifiers.SelectedIndex = Math.Max(0, Array.IndexOf(Mods, currentMod)); key.SelectedItem = currentKey;
    }
}
