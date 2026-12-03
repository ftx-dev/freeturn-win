using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FreeTurn.Core;

/// <summary>Веб-сессия VK для ядра 5.0.0. Файл читает само ядро из каталога состояния.
/// В настройки и логи строка Cookie не пишется.</summary>
public static class VkSession
{
    public const string FileName = "vk_session.json";
    public const string DesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    static readonly Regex RemixSid = new(@"(?:^|;\s*)remixsid=[^;\s]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public readonly record struct Data(string Cookies, string UserAgent);

    public static string PathFor(string stateDir) => Path.Combine(stateDir, FileName);

    public static bool HasRemixSid(string? cookies) =>
        !string.IsNullOrWhiteSpace(cookies) && RemixSid.IsMatch(cookies);

    public static bool HasAccount(string stateDir) => Load(stateDir) is not null;

    public static Data? Load(string stateDir)
    {
        var path = PathFor(stateDir);
        if (!File.Exists(path)) return null;
        try
        {
            var stored = JsonSerializer.Deserialize<FileBody>(File.ReadAllText(path));
            if (stored is null || !HasRemixSid(stored.Cookies)) return null;
            return new Data(stored.Cookies, stored.UserAgent ?? "");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save(string stateDir, string cookies, string userAgent)
    {
        if (!HasRemixSid(cookies)) return;
        Directory.CreateDirectory(stateDir);
        var path = PathFor(stateDir);
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(new FileBody { Cookies = cookies, UserAgent = userAgent });
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    public static void Clear(string stateDir)
    {
        try { File.Delete(PathFor(stateDir)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Собирает Cookie для ядра. Вход готов, когда среди кук vk.ru или vk.com есть remixsid.
    /// Одинаковые имена схлопываются, vk.ru важнее vk.com.</summary>
    public static string? CookieHeader(IEnumerable<(string Name, string Value, string Domain)> cookies)
    {
        var ranked = new Dictionary<string, (string Value, int Rank)>(StringComparer.Ordinal);
        foreach (var (name, value, domain) in cookies)
        {
            var cookieName = name.Trim();
            var cookieValue = value.Trim();
            if (cookieName.Length == 0 || cookieValue.Length == 0) continue;
            if (cookieName.IndexOfAny(['\r', '\n']) >= 0 || cookieValue.IndexOfAny(['\r', '\n']) >= 0) continue;
            var rank = HostRank(domain);
            if (rank == 0) continue;
            if (!ranked.TryGetValue(cookieName, out var previous) || rank > previous.Rank)
                ranked[cookieName] = (cookieValue, rank);
        }
        if (!ranked.Keys.Any(n => n.Equals("remixsid", StringComparison.OrdinalIgnoreCase))) return null;
        var names = ranked.Keys.OrderBy(n => n.Equals("remixsid", StringComparison.OrdinalIgnoreCase) ? "" : n, StringComparer.Ordinal);
        return string.Join("; ", names.Select(n => $"{n}={ranked[n].Value}"));
    }

    static int HostRank(string domain)
    {
        var host = domain.Trim().TrimStart('.');
        if (host.Equals("vk.ru", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".vk.ru", StringComparison.OrdinalIgnoreCase))
            return 2;
        if (host.Equals("vk.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".vk.com", StringComparison.OrdinalIgnoreCase))
            return 1;
        return 0;
    }

    sealed class FileBody
    {
        [JsonPropertyName("cookies")] public string Cookies { get; set; } = "";
        [JsonPropertyName("ua")] public string UserAgent { get; set; } = "";
    }
}
