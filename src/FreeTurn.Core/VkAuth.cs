using System.Net.Http;
using System.Text.Json;

namespace FreeTurn.Core;

public enum VkCallStatus
{
    Created,
    Rejected,
    Unreachable,
    Malformed,
}

/// <summary>Ответ <c>calls.start</c>. Ссылка и текст ошибки приходят от VK; токен сюда не кладётся.</summary>
public readonly record struct VkCallOutcome(VkCallStatus Status, string? JoinLink, int ErrorCode, string ErrorMessage)
{
    public static VkCallOutcome Created(string link) => new(VkCallStatus.Created, link, 0, "");
    public static VkCallOutcome Rejected(int code, string message) => new(VkCallStatus.Rejected, null, code, message ?? "");
    public static VkCallOutcome Unreachable() => new(VkCallStatus.Unreachable, null, 0, "");
    public static VkCallOutcome BadResponse() => new(VkCallStatus.Malformed, null, 0, "");

    /// <summary>error_code 5 — VK больше не принимает сохранённый токен.</summary>
    public bool SessionExpired => Status == VkCallStatus.Rejected && ErrorCode == 5;
}

/// <summary>Вход VK и создание звонка от аккаунта. Тот же implicit flow, что в клиенте для iPhone:
/// окно открывает <see cref="AuthorizeUrl"/>, из редиректа забирается access_token, затем
/// <c>calls.start</c> возвращает ссылку. Токен в ядро не передаётся и в ссылку не попадает.</summary>
public static class VkAuth
{
    public const string ApiVersion = "5.131";

    /// <summary>Приложение и scope, с которыми вход уже работает в iOS-клиенте.
    /// <c>display=page</c> — форма для окна на компьютере, не для телефона.</summary>
    public const string AuthorizeUrl =
        "https://oauth.vk.com/authorize?client_id=7793118&scope=video&redirect_uri=https://oauth.vk.com/blank.html&response_type=token&display=page&v=5.131";

    public static readonly string[] ApiHosts = ["api.vk.ru", "api.vk.com"];

    public static string? AccessTokenFromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var fragment = Part(url, '#');
        var token = Query(fragment, "access_token");
        if (token is null)
        {
            var query = Part(url, '?');
            if (fragment.Length > 0)
            {
                var cut = query.IndexOf('#');
                if (cut >= 0) query = query[..cut];
            }
            token = Query(query, "access_token");
        }
        return string.IsNullOrEmpty(token) ? null : Decode(token);
    }

    /// <summary>Холодный вход VK ID иногда отдаёт silent_token. Повторный заход на authorize
    /// уже с куками сессии возвращает обычный access_token.</summary>
    public static bool IsSilentTokenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || AccessTokenFromUrl(url) is not null) return false;
        var fragment = Decode(Part(url, '#'));
        return fragment.Contains("silent_token", StringComparison.Ordinal);
    }

    public static VkCallOutcome ParseStartResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return VkCallOutcome.BadResponse();
            if (root.TryGetProperty("error", out var error))
            {
                var code = error.TryGetProperty("error_code", out var codeNode) && codeNode.TryGetInt32(out var n) ? n : -1;
                var message = error.TryGetProperty("error_msg", out var messageNode) ? messageNode.GetString() ?? "" : "";
                return VkCallOutcome.Rejected(code, message);
            }
            if (root.TryGetProperty("response", out var response)
                && response.TryGetProperty("join_link", out var link)
                && link.GetString() is { Length: > 0 } join)
                return VkCallOutcome.Created(join);
            return VkCallOutcome.BadResponse();
        }
        catch (JsonException)
        {
            return VkCallOutcome.BadResponse();
        }
    }

    /// <summary>Сначала vk.ru, затем vk.com. Ошибка VK — окончательный ответ; к другому хосту
    /// переходим только если сеть или HTTP не ответили.</summary>
    public static async Task<VkCallOutcome> StartCallAsync(HttpClient http, string accessToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken)) return VkCallOutcome.Rejected(5, "");
        foreach (var host in ApiHosts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{host}/method/calls.start");
                request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["v"] = ApiVersion,
                    ["access_token"] = accessToken,
                });
                using var response = await http.SendAsync(request, limit.Token).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) continue;
                return ParseStartResponse(body);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            catch (HttpRequestException)
            {
            }
        }
        return VkCallOutcome.Unreachable();
    }

    static string Part(string url, char mark)
    {
        var at = url.IndexOf(mark);
        return at < 0 || at + 1 >= url.Length ? "" : url[(at + 1)..];
    }

    static string? Query(string text, string name)
    {
        if (text.Length == 0) return null;
        foreach (var pair in text.Split('&'))
        {
            var cut = pair.IndexOf('=');
            if (cut <= 0) continue;
            if (pair[..cut] == name) return pair[(cut + 1)..];
        }
        return null;
    }

    static string Decode(string value)
    {
        try { return Uri.UnescapeDataString(value); }
        catch (UriFormatException) { return value; }
    }
}
