using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FreeTurn.Core;

namespace FreeTurnX.Services;

/// <summary>Токен VK лежит в профиле пользователя, закрытый DPAPI. В настройки, логи и ссылку он не пишется.</summary>
public static class VkAccount
{
    const string TokenFile = "vk-token.bin";
    const string WebViewFolder = "vk-webview";

    public static string WebViewDirectory(string dataDirectory) => Path.Combine(dataDirectory, WebViewFolder);

    public static bool HasToken(string dataDirectory) => Load(dataDirectory) is not null;

    public static string? Load(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, TokenFile);
        if (!File.Exists(path)) return null;
        try
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            var token = Encoding.UTF8.GetString(plain);
            return token.Length == 0 ? null : token;
        }
        catch (Exception e) when (e is CryptographicException or FormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save(string dataDirectory, string token)
    {
        Directory.CreateDirectory(dataDirectory);
        var path = Path.Combine(dataDirectory, TokenFile);
        var tmp = path + ".tmp";
        var protectedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(tmp, protectedBytes);
        File.Move(tmp, path, overwrite: true);
    }

    public static void ClearToken(string dataDirectory)
    {
        try { File.Delete(Path.Combine(dataDirectory, TokenFile)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static void SignOut(string dataDirectory)
    {
        ClearToken(dataDirectory);
        try
        {
            var web = WebViewDirectory(dataDirectory);
            if (Directory.Exists(web)) Directory.Delete(web, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static async Task<VkCallOutcome> CreateCallAsync(string accessToken, CancellationToken cancellationToken = default)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        return await VkAuth.StartCallAsync(http, accessToken, cancellationToken).ConfigureAwait(false);
    }
}
