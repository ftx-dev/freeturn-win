using System.Text.RegularExpressions;

namespace FreeTurn.Core;

/// <summary>Сервис звонка в режиме реле. Пустое и неизвестное значение — VK, чтобы старые серверы не сменили провайдера.</summary>
public static class ProviderOrigin
{
    public const string Vk = "vk.ru";
    public const string Ok = "ok.ru";
    public const string Telemost = "telemost.yandex.ru";
    public const string Workspace = "calls.myteam.mail.ru";
    public static readonly string[] Values = [Vk, Ok, Telemost, Workspace];

    public static string Normalize(string? raw) => Values.Contains(raw) ? raw! : Vk;

    public static string? FromWire(string? provider) => provider switch
    {
        "ok" => Ok,
        "telemost" => Telemost,
        "workspace" => Workspace,
        _ => null,
    };

    public static bool IsKnownProvider(string? provider) =>
        provider is Provider.Relay or Provider.Direct || FromWire(provider) is not null;

    public static bool NeedsAccount(string origin) => origin is Vk or Ok;
    public static bool AllowsManyLinks(string origin) => origin != Telemost;

    public static string? From(string raw)
    {
        var host = Host(raw);
        if (host is null) return null;
        if (Matches(host, "vk.ru") || Matches(host, "vk.com")) return Vk;
        if (Matches(host, "ok.ru") || Matches(host, "odnoklassniki.ru")) return Ok;
        if (host.StartsWith("telemost.yandex.", StringComparison.Ordinal) || host.StartsWith("telemost.360.yandex.", StringComparison.Ordinal))
            return Telemost;
        if (host == Workspace) return Workspace;
        return null;
    }

    public static bool IsForeign(string raw) => Host(raw) is { } host && host.Contains('.') && From(raw) is null;

    static bool Matches(string host, string root) => host == root || host.EndsWith("." + root, StringComparison.Ordinal);

    static string? Host(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed.Any(char.IsWhiteSpace)) return null;
        if (!trimmed.Contains("://", StringComparison.Ordinal)) trimmed = "https://" + trimmed;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return null;
        var host = uri.Host.TrimEnd('.').ToLowerInvariant();
        return host.Contains('.') ? host : null;
    }
}

public static class VkLinkMode
{
    public const string Single = "single";
    public const string Parallel = "parallel";
    public const string Fallback = "fallback";
    public static readonly string[] Values = [Single, Parallel, Fallback];
    public static string Normalize(string? raw) => Values.Contains(raw) ? raw! : Single;
}

public static class TelemostPerf
{
    public const string Eco = "eco";
    public const string Balanced = "balanced";
    public const string Fast = "fast";
    public static readonly string[] Values = [Eco, Balanced, Fast];
    public static string Normalize(string? raw) => Values.Contains(raw) ? raw! : Balanced;
}

public static partial class CallLinkSplit
{
    static readonly Regex Glued = new(@"(?<=\S)(?=https?://)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<string> Split(string raw)
    {
        var seen = new HashSet<string>();
        var result = new List<string>();
        foreach (var part in Glued.Replace(raw, " ").Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
            if (seen.Add(part)) result.Add(part);
        return result;
    }
}
