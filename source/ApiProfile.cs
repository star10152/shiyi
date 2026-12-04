namespace Shiyi;

internal sealed record ApiProfile(string Id, string Name, ApiConfiguration Configuration)
{
    public override string ToString() => Name;
}

internal static class ApiProfileCatalog
{
    public static List<ApiProfile> Upsert(IReadOnlyList<ApiProfile> profiles, string name, TranslationOptions options, out ApiProfile saved)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 40 || name.Any(char.IsControl))
            throw new InvalidOperationException("请填写 1–40 个字符的配置名称，不能包含换行。");
        if (options.Provider is not (TranslationProvider.DeepSeek or TranslationProvider.Custom))
            throw new InvalidOperationException("请选择 DeepSeek 或自定义兼容 API 后保存配置。");
        options.Validate();
        var result = profiles.ToList();
        int index = result.FindIndex(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase));
        var configuration = new ApiConfiguration(options.Provider, options.BaseUrl.Trim(), options.Model.Trim(), SecretStore.Protect(options.Key), (options.ExtraPrompt ?? "").Trim());
        saved = new ApiProfile(index < 0 ? Guid.NewGuid().ToString("N") : result[index].Id, name, configuration);
        if (index < 0) result.Add(saved); else result[index] = saved;
        return result;
    }
}
