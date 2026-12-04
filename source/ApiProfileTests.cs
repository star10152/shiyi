using System.Text.Json;

namespace Shiyi;

internal static class ApiProfileTests
{
    public static void Register(Action<string, Action> test)
    {
        void Check(bool value) { if (!value) throw new InvalidOperationException("API 配置收藏检查失败"); }
        test("命名 API 配置兼容旧设置且保存时不改变当前接口", () =>
        {
            var settings = JsonSerializer.Deserialize<AppSettings>("{\"Provider\":1,\"ApiModel\":\"old-model\"}")!;
            var original = settings.ApiConfiguration;
            settings.ApiProfiles = ApiProfileCatalog.Upsert(settings.ApiProfiles, "本机翻译", new TranslationOptions(TranslationProvider.Custom, "http://127.0.0.1:8123/v1", "local", ""), out var saved);
            var loaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
            Check(settings.ApiConfiguration == original && loaded.ApiConfiguration == original && loaded.ApiProfiles.Single() == saved);
        });
        test("多组 API 名称地址模型与加密密钥可独立往返保存", () =>
        {
            var profiles = ApiProfileCatalog.Upsert(Array.Empty<ApiProfile>(), "日常接口", new TranslationOptions(TranslationProvider.DeepSeek, "https://api.deepseek.com", "model-one", "fake-key-profile-one"), out _);
            profiles = ApiProfileCatalog.Upsert(profiles, "备用接口", new TranslationOptions(TranslationProvider.Custom, "https://example.test/v1/chat/completions", "model-two", "fake-key-profile-two"), out _);
            var json = JsonSerializer.Serialize(new AppSettings { ApiProfiles = profiles });
            Check(!json.Contains("fake-key-profile-one") && !json.Contains("fake-key-profile-two"));
            var loaded = JsonSerializer.Deserialize<AppSettings>(json)!.ApiProfiles;
            Check(loaded.Count == 2 && loaded[1].Name == "备用接口" && loaded[1].Configuration.Model == "model-two"
                && loaded[1].Configuration.BaseUrl.EndsWith("/v1/chat/completions")
                && SecretStore.Unprotect(loaded[0].Configuration.EncryptedKey) == "fake-key-profile-one"
                && SecretStore.Unprotect(loaded[1].Configuration.EncryptedKey) == "fake-key-profile-two");
        });
        test("同名 API 更新保留标识并避免重复，原列表和其他配置不变", () =>
        {
            var options = new TranslationOptions(TranslationProvider.Custom, "http://localhost:8123/v1", "before", "first-key");
            var original = ApiProfileCatalog.Upsert(Array.Empty<ApiProfile>(), " WorkBuddy ", options, out var first);
            original = ApiProfileCatalog.Upsert(original, "其他", options, out var second);
            var updated = ApiProfileCatalog.Upsert(original, "workbuddy", options with { Model = "after", Key = "replacement-key" }, out var replacement);
            Check(updated.Count == 2 && replacement.Id == first.Id && replacement.Name == "workbuddy"
                && updated[1] == second && original[0].Configuration.Model == "before"
                && SecretStore.Unprotect(original[0].Configuration.EncryptedKey) == "first-key"
                && SecretStore.Unprotect(replacement.Configuration.EncryptedKey) == "replacement-key");
        });
        test("API 收藏拒绝空名称、超长名称、控制字符及无效接口", () =>
        {
            var valid = new TranslationOptions(TranslationProvider.Custom, "http://localhost:8123/v1", "local", "");
            foreach (var (name, options) in new[] { (" ", valid), (new string('名', 41), valid), ("接口\n名称", valid),
                ("免费", valid with { Provider = TranslationProvider.Free }), ("缺少模型", valid with { Model = "" }),
                ("不安全地址", valid with { BaseUrl = "http://example.test/v1" }) })
            {
                bool rejected = false;
                try { ApiProfileCatalog.Upsert(Array.Empty<ApiProfile>(), name, options, out _); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected);
            }
        });
        test("附加提示词兼容旧配置，并随命名配置独立保存和应用", () =>
        {
            var legacy = JsonSerializer.Deserialize<AppSettings>("{\"Provider\":2,\"ApiBaseUrl\":\"http://localhost:8123\",\"ApiModel\":\"local\"}")!;
            var legacyProfile = JsonSerializer.Deserialize<ApiConfiguration>("{\"Provider\":2,\"BaseUrl\":\"http://localhost:8123\",\"Model\":\"local\",\"EncryptedKey\":\"\"}")!;
            Check(legacy.ApiExtraPrompt == "" && legacyProfile.ExtraPrompt == "");
            var options = new TranslationOptions(TranslationProvider.Custom, "http://localhost:8123/v1", "local", "", "自然中文");
            legacy.ApiProfiles = ApiProfileCatalog.Upsert(legacy.ApiProfiles, "自然中文", options, out _);
            legacy.ApiProfiles = ApiProfileCatalog.Upsert(legacy.ApiProfiles, "学术术语", options with { ExtraPrompt = "保持学术术语准确" }, out _);
            var loaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(legacy))!;
            Check(loaded.ApiProfiles[0].Configuration.ExtraPrompt == "自然中文" && loaded.ApiProfiles[1].Configuration.ExtraPrompt == "保持学术术语准确");
            Check(loaded.ApiExtraPrompt == "");
            loaded.ApplyApi(loaded.ApiProfiles[1].Configuration);
            Check(loaded.ApiExtraPrompt == "保持学术术语准确" && TranslationOptions.FromSettings(loaded).ExtraPrompt == loaded.ApiExtraPrompt);
            loaded.ApplyApi(loaded.ApiConfiguration with { ExtraPrompt = "" });
            Check(loaded.ApiExtraPrompt == "");
        });
    }
}
