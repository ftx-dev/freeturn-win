using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FreeTurn.Core;
using FreeTurnX.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using static FreeTurnX.Strings;

namespace FreeTurnX.Views;

/// <summary>Окно входа VK. Как только в куках появляется remixsid, окно закрывается.
/// Строка Cookie остаётся только у вызывающего кода и в vk_session.json.</summary>
public sealed class VkAuthWindow : Window
{
    static readonly string[] CookieUrls = ["https://vk.ru/", "https://login.vk.ru/", "https://vk.com/", "https://login.vk.com/", "https://id.vk.ru/"];

    readonly TextBlock hint;
    readonly DispatcherTimer timer;
    bool done;

    public string? Cookies { get; private set; }
    public string UserAgent { get; private set; } = VkSession.DesktopUserAgent;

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
            Text = L("Войдите в аккаунт VK. Подойдёт отдельный аккаунт, не основной."),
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

        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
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
            core.Settings.UserAgent = VkSession.DesktopUserAgent;
            timer.Tick += (_, _) => { _ = Harvest(core); };
            core.NavigationCompleted += (_, _) => { _ = Harvest(core); };
            timer.Start();
            try
            {
                if (!done) core.Navigate("https://vk.ru/");
            }
            catch (InvalidOperationException)
            {
                hint.Text = L("Не удалось открыть окно входа VK.");
            }
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            web.Dispose();
        };
        Loaded += async (_, _) =>
        {
            try { await web.EnsureCoreWebView2Async(); }
            catch (Exception e) when (e is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                hint.Text = L("Не удалось открыть окно входа VK.");
            }
        };
    }

    async Task Harvest(CoreWebView2 core)
    {
        if (done) return;
        var found = new List<(string Name, string Value, string Domain)>();
        foreach (var url in CookieUrls)
        {
            IReadOnlyList<CoreWebView2Cookie> cookies;
            try { cookies = await core.CookieManager.GetCookiesAsync(url); }
            catch (InvalidOperationException) { return; }
            foreach (var cookie in cookies)
            {
                if (string.IsNullOrEmpty(cookie.Name) || string.IsNullOrEmpty(cookie.Value)) continue;
                found.Add((cookie.Name, cookie.Value, cookie.Domain));
            }
        }
        var header = VkSession.CookieHeader(found);
        if (header is null) return;
        done = true;
        timer.Stop();
        Cookies = header;
        UserAgent = VkSession.DesktopUserAgent;
        _ = Dispatcher.BeginInvoke(() =>
        {
            try { DialogResult = true; }
            catch (InvalidOperationException) { }
        });
    }
}
