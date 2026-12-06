using System;
using System.IO;
using FreeTurn.Core;

namespace FreeTurnX.Services;

/// <summary>Веб-сессия OK в каталоге состояния ядра, отдельно от VK.</summary>
public static class OkAccount
{
    const string WebViewFolder = "ok-webview";

    public static string WebViewDirectory(string dataDirectory) => Path.Combine(dataDirectory, WebViewFolder);

    public static bool HasAccount(string dataDirectory) => OkSession.HasAccount(VkAccount.StateDirectory(dataDirectory));

    public static void Save(string dataDirectory, string cookies, string userAgent) =>
        OkSession.Save(VkAccount.StateDirectory(dataDirectory), cookies, userAgent);

    public static void SignOut(string dataDirectory)
    {
        OkSession.Clear(VkAccount.StateDirectory(dataDirectory));
        try
        {
            var web = WebViewDirectory(dataDirectory);
            if (Directory.Exists(web)) Directory.Delete(web, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
