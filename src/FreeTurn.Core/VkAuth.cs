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

/// <summary>Создание звонка от веб-сессии VK. Токен выпускается на один запрос и никуда не сохраняется.
/// Куки в ядро передаются отдельно, через <c>vk_session.json</c>.</summary>
public static class VkAuth
{
    public const string ApiVersion = "5.276";
    public const string WebTokenAppId = "6287487";
    public const string WebTokenUrl = "https://login.vk.ru/?act=web_token";

    public static readonly string[] ApiHosts = ["api.vk.ru", "api.vk.com"];

    public static string? AccessTokenFromWebToken(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
            if (!data.TryGetProperty("access_token", out var token)) return null;
            var value = token.GetString();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        catch (JsonException)
        {
            return null;
        }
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

    /// <summary>Сначала выпускает web_token из кук, затем <c>calls.start</c>. Сначала vk.ru, затем vk.com.
    /// Ошибка VK — окончательный ответ; к другому хосту переходим только если сеть или HTTP не ответили.
    /// Токен в адрес не попадает.</summary>
    public static async Task<VkCallOutcome> StartCallAsync(HttpClient http, string cookieHeader, CancellationToken cancellationToken = default)
    {
        if (!VkSession.HasRemixSid(cookieHeader)) return VkCallOutcome.Rejected(5, "");
        var minted = await MintWebTokenAsync(http, cookieHeader, cancellationToken).ConfigureAwait(false);
        if (minted.TransportFailed) return VkCallOutcome.Unreachable();
        if (minted.Token is not { Length: > 0 } accessToken) return VkCallOutcome.Rejected(5, "");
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

    static async Task<(string? Token, bool TransportFailed)> MintWebTokenAsync(HttpClient http, string cookieHeader, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, WebTokenUrl);
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            request.Headers.TryAddWithoutValidation("Origin", "https://vk.ru");
            request.Headers.TryAddWithoutValidation("Referer", "https://vk.ru/");
            request.Headers.TryAddWithoutValidation("User-Agent", VkSession.DesktopUserAgent);
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["version"] = "1",
                ["app_id"] = WebTokenAppId,
            });
            using var response = await http.SendAsync(request, limit.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return (null, false);
            return (AccessTokenFromWebToken(body), false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, true);
        }
        catch (HttpRequestException)
        {
            return (null, true);
        }
    }
}
