using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using FreeTurn.Core;

namespace FreeTurnX.Services;

/// <summary>Веб-сессия VK лежит в каталоге состояния ядра, в том виде, в котором ядро её читает.
/// Старый OAuth-токен при выходе удаляется: ядру 5.0.0 он не подходит.</summary>
public static class VkAccount
{
    const string TokenFile = "vk-token.bin";
    const string WebViewFolder = "vk-webview";

    public static string StateDirectory(string dataDirectory) => Path.Combine(dataDirectory, "core-state");

    public static string WebViewDirectory(string dataDirectory) => Path.Combine(dataDirectory, WebViewFolder);

    public static bool HasAccount(string dataDirectory) => VkSession.HasAccount(StateDirectory(dataDirectory));

    public static string? LoadCookies(string dataDirectory) => VkSession.Load(StateDirectory(dataDirectory))?.Cookies;

    public static void Save(string dataDirectory, string cookies, string userAgent) =>
        VkSession.Save(StateDirectory(dataDirectory), cookies, userAgent);

    public static void SignOut(string dataDirectory)
    {
        VkSession.Clear(StateDirectory(dataDirectory));
        try { File.Delete(Path.Combine(dataDirectory, TokenFile)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        try
        {
            var web = WebViewDirectory(dataDirectory);
            if (Directory.Exists(web)) Directory.Delete(web, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static async Task<VkCallOutcome> CreateCallAsync(string cookieHeader, CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        return await VkAuth.StartCallAsync(http, cookieHeader, cancellationToken).ConfigureAwait(false);
    }
}
