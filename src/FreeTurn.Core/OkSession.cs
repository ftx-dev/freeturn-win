using System.Text.Json;
using System.Text.Json.Serialization;

namespace FreeTurn.Core;

/// <summary>Веб-сессия OK. Файл читает ядро из каталога состояния. Строка Cookie в логи не пишется.</summary>
public static class OkSession
{
    public const string FileName = "ok_session.json";

    public readonly record struct Data(string Cookies, string UserAgent);

    public static string PathFor(string stateDir) => Path.Combine(stateDir, FileName);

    public static bool HasAuthCode(string? cookies) =>
        !string.IsNullOrWhiteSpace(cookies) && cookies.Contains("AUTHCODE=", StringComparison.OrdinalIgnoreCase);

    public static bool HasAccount(string stateDir) => Load(stateDir) is not null;

    public static Data? Load(string stateDir)
    {
        var path = PathFor(stateDir);
        if (!File.Exists(path)) return null;
        try
        {
            var stored = JsonSerializer.Deserialize<FileBody>(File.ReadAllText(path));
            if (stored is null || !HasAuthCode(stored.Cookies)) return null;
            return new Data(stored.Cookies, stored.UserAgent ?? "");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save(string stateDir, string cookies, string userAgent)
    {
        if (!HasAuthCode(cookies)) return;
        Directory.CreateDirectory(stateDir);
        var path = PathFor(stateDir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new FileBody { Cookies = cookies, UserAgent = userAgent }));
        File.Move(tmp, path, overwrite: true);
    }

    public static void Clear(string stateDir)
    {
        try { File.Delete(PathFor(stateDir)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Cookie для ядра. Вход готов, когда есть AUTHCODE с ok.ru или odnoklassniki.ru.</summary>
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
        if (!ranked.Keys.Any(n => n.Equals("AUTHCODE", StringComparison.OrdinalIgnoreCase))) return null;
        return string.Join("; ", ranked.Keys.Order(StringComparer.Ordinal).Select(n => $"{n}={ranked[n].Value}"));
    }

    static int HostRank(string domain)
    {
        var host = domain.Trim().TrimStart('.').ToLowerInvariant();
        if (host == "ok.ru" || host.EndsWith(".ok.ru", StringComparison.Ordinal)) return 2;
        if (host == "odnoklassniki.ru" || host.EndsWith(".odnoklassniki.ru", StringComparison.Ordinal)) return 1;
        return 0;
    }

    sealed class FileBody
    {
        [JsonPropertyName("cookies")] public string Cookies { get; set; } = "";
        [JsonPropertyName("userAgent")] public string? UserAgent { get; set; }
    }
}
