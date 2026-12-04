using System.Net.Http.Headers;
using System.Text.Json;

namespace Shiyi;

internal sealed record ApiBalanceResult(bool Supported, string Summary, string Detail);

internal static class ApiBalance
{
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };

    public static Uri Endpoint(TranslationOptions options)
    {
        var chat = options.Endpoint();
        return new UriBuilder(chat) { Path = "/user/balance", Query = "", Fragment = "" }.Uri;
    }

    public static async Task<ApiBalanceResult> QueryAsync(TranslationOptions options, CancellationToken token)
    {
        if (options.Provider == TranslationProvider.Free) return new(false, "", "");
        options.Validate();
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint(options));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(options.Key))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Key);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, token);
        int code = (int)response.StatusCode;
        if (code is 404 or 405 or 501 or >= 300 and <= 399) return new(false, "", "");
        string body = await response.Content.ReadAsStringAsync(token);
        if (code is 401 or 403) throw new InvalidOperationException("API Key 无效或无余额查询权限。");
        if (!response.IsSuccessStatusCode) return new(false, "", "");
        return Parse(body);
    }

    public static ApiBalanceResult Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new(false, "", "");

            if (root.TryGetProperty("balance_infos", out var infos) && infos.ValueKind == JsonValueKind.Array)
            {
                bool available = !root.TryGetProperty("is_available", out var avail) || avail.ValueKind != JsonValueKind.False;
                var items = new List<(string Currency, string Total, string Granted, string Topped)>();
                foreach (var item in infos.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string currency = ReadString(item, "currency");
                    string total = ReadString(item, "total_balance");
                    if (string.IsNullOrEmpty(total)) continue;
                    items.Add((currency, total, ReadString(item, "granted_balance"), ReadString(item, "topped_up_balance")));
                }
                if (items.Count == 0) return new(true, available ? "余额 0" : "余额已用尽", "点击刷新余额");
                var primary = items.FirstOrDefault(x => x.Currency.Equals("CNY", StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrEmpty(primary.Total)) primary = items[0];
                string summary = "余额 " + FormatAmount(primary.Currency, primary.Total) + (available ? "" : " (已用尽)");
                var details = items.Select(x =>
                {
                    var parts = new List<string> { "总余额 " + FormatAmount(x.Currency, x.Total) };
                    if (!string.IsNullOrEmpty(x.Topped)) parts.Add("充值 " + FormatAmount(x.Currency, x.Topped));
                    if (!string.IsNullOrEmpty(x.Granted)) parts.Add("赠金 " + FormatAmount(x.Currency, x.Granted));
                    return string.Join(" · ", parts);
                });
                return new(true, summary, string.Join("\n", details) + "\n点击刷新余额");
            }

            foreach (var key in new[] { "total_available", "balance", "remaining_balance" })
            {
                string val = ReadString(root, key);
                if (!string.IsNullOrEmpty(val))
                {
                    string currency = ReadString(root, "currency");
                    string formatted = FormatAmount(currency, val);
                    return new(true, "余额 " + formatted, $"可用余额 {formatted}\n点击刷新余额");
                }
            }
            return new(false, "", "");
        }
        catch (JsonException) { return new(false, "", ""); }
    }

    static string ReadString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop)) return "";
        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString()?.Trim() ?? "",
            JsonValueKind.Number => prop.GetRawText(),
            _ => ""
        };
    }

    static string FormatAmount(string currency, string amount) => currency.ToUpperInvariant() switch
    {
        "CNY" or "RMB" => "¥" + amount,
        "USD" => "$" + amount,
        "" => amount,
        _ => $"{amount} {currency.ToUpperInvariant()}"
    };
}
