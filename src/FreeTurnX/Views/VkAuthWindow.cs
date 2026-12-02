using System;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FreeTurn.Core;
using FreeTurnX.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static FreeTurnX.Strings;

namespace FreeTurnX.Views;

/// <summary>Окно входа VK. Токен забирается из редиректа и сразу забывается окном после закрытия:
/// вызывающий код сохраняет его сам. Адрес с токеном никуда не пишется.</summary>
public sealed class VkAuthWindow : Window
{
    const string WatchScript = """
        (function() {
          if (window.__ftVkWatch) return;
          window.__ftVkWatch = true;
          function push() { try { chrome.webview.postMessage(location.href); } catch (e) {} }
          window.addEventListener('hashchange', push);
          setInterval(push, 400);
        })();
        """;

    readonly TextBlock hint;
    bool done;
    bool retriedSilent;

    public string? Token { get; private set; }

    public VkAuthWindow(string dataDirectory)
    {
        Title = L("Войти в VK");
        Width = 480;
        Height = 720;
        MinWidth = 400;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        hint = new TextBlock
        {
            Text = L("Подтвердите вход в аккаунт VK. Ссылка на звонок подставится сама."),
            Margin = new Thickness(14, 10, 14, 10),
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
        };
        grid.Children.Add(hint);
        var web = new WebView2
        {
            CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = VkAccount.WebViewDirectory(dataDirectory) },
        };
        Grid.SetRow(web, 1);
        grid.Children.Add(web);
        var cancel = Ui.Button(L("Отмена"), Close);
        cancel.Margin = new Thickness(14, 8, 14, 12);
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(cancel, 2);
        grid.Children.Add(cancel);
        Content = grid;

        web.CoreWebView2InitializationCompleted += async (_, e) =>
        {
            if (!e.IsSuccess)
            {
                hint.Text = L("Не удалось открыть окно входа VK.");
                return;
            }
            if (done) return;
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.NavigationStarting += (_, n) => Consider(n.Uri, core);
            core.NavigationCompleted += async (_, _) =>
            {
                if (done) return;
                try { Consider(Unquote(await core.ExecuteScriptAsync("window.location.href")), core); }
                catch (InvalidOperationException) { }
            };
            core.WebMessageReceived += (_, m) => Consider(m.TryGetWebMessageAsString(), core);
            try
            {
                await core.AddScriptToExecuteOnDocumentCreatedAsync(WatchScript);
                if (!done) core.Navigate(VkAuth.AuthorizeUrl);
            }
            catch (InvalidOperationException)
            {
                hint.Text = L("Не удалось открыть окно входа VK.");
            }
        };
        Closed += (_, _) => web.Dispose();
        Loaded += async (_, _) =>
        {
            try { await web.EnsureCoreWebView2Async(); }
            catch (Exception e) when (e is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                hint.Text = L("Не удалось открыть окно входа VK.");
            }
        };
    }

    void Consider(string? url, CoreWebView2 core)
    {
        if (done || string.IsNullOrEmpty(url)) return;
        var token = VkAuth.AccessTokenFromUrl(url);
        if (token is not null)
        {
            done = true;
            Token = token;
            Dispatcher.BeginInvoke(() =>
            {
                try { DialogResult = true; }
                catch (InvalidOperationException) { }
            });
            return;
        }
        if (!retriedSilent && VkAuth.IsSilentTokenUrl(url))
        {
            retriedSilent = true;
            try { core.Navigate(VkAuth.AuthorizeUrl); } catch (InvalidOperationException) { }
        }
    }

    static string Unquote(string value)
    {
        if (value.Length >= 2 && value[0] == '"')
        {
            try { return JsonSerializer.Deserialize<string>(value) ?? ""; }
            catch (JsonException) { return ""; }
        }
        return value;
    }
}
