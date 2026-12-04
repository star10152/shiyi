using System.Security.Cryptography;
using System.Text;

namespace Shiyi;

internal enum TranslationProvider { Free, DeepSeek, Custom }

internal sealed record ApiConfiguration(TranslationProvider Provider, string BaseUrl, string Model, string EncryptedKey, string ExtraPrompt = "");

internal sealed record TranslationOptions(TranslationProvider Provider, string BaseUrl, string Model, string Key, string ExtraPrompt = "")
{
    public const int MaxPromptLength = 2000;
    public string DisplayName => ProviderName(Provider);
    public static string ProviderName(TranslationProvider provider) => provider switch { TranslationProvider.DeepSeek => "DeepSeek", TranslationProvider.Custom => "自定义 API", _ => "MyMemory" };
    public static TranslationOptions FromSettings(AppSettings settings) => new(settings.Provider, settings.ApiBaseUrl, settings.ApiModel,
        settings.Provider == TranslationProvider.Free ? "" : SecretStore.Unprotect(settings.EncryptedApiKey), settings.ApiExtraPrompt ?? "");
    public Uri Endpoint()
    {
        if (!Uri.TryCreate(BaseUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("API 地址须为 HTTPS；本机 localhost / 127.0.0.1 可使用 HTTP。地址中请勿填写密钥、查询参数或片段。");
        string path = uri.AbsolutePath.TrimEnd('/');
        return new UriBuilder(uri) { Path = path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ? path : path + "/chat/completions" }.Uri;
    }
    public void Validate()
    {
        if (Provider == TranslationProvider.Free) return;
        var endpoint = Endpoint();
        if (string.IsNullOrWhiteSpace(Model) || Model.Length > 200 || Model.Any(char.IsControl))
            throw new InvalidOperationException("请填写正确的模型名称。");
        if (Key.Any(char.IsControl)) throw new InvalidOperationException("API Key 包含换行等无效字符，请重新填写。");
        if ((ExtraPrompt ?? "").Length > MaxPromptLength || (ExtraPrompt ?? "").Any(c => char.IsControl(c) && c != '\r' && c != '\n' && c != '\t'))
            throw new InvalidOperationException($"附加翻译提示词最多 {MaxPromptLength} 个字符，不能包含无效控制字符。");
        if (string.IsNullOrWhiteSpace(Key) && !endpoint.IsLoopback)
            throw new InvalidOperationException("请填写 API Key。本机免密钥服务可以留空。");
    }
    public string CacheNamespace => $"{Provider}\n{Endpoint()}\n{Model}\n{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key)))}\n{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((ExtraPrompt ?? "").Trim())))}";
}

internal static class SecretStore
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Shiyi.ApiKey.v1");
    public static string Protect(string text)
    {
        if (text.Length == 0) return "";
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        try { return Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public static string Unprotect(string encrypted)
    {
        if (string.IsNullOrEmpty(encrypted)) return "";
        try
        {
            byte[] bytes = ProtectedData.Unprotect(Convert.FromBase64String(encrypted), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        { throw new InvalidOperationException("已保存的密钥无法解密，请在“翻译 API 设置”中重新填写。", e); }
    }
}
