using System.Text.Json.Serialization;

namespace FreeTurn.Core;

public static class Provider
{
    /// <summary>Через TURN-реле звонков; "vk" - wire-значение ядра.</summary>
    public const string Relay = "vk";
    public const string Direct = "direct";
    public static readonly string[] Values = [Relay, Direct];
}

public static class ObfProfile
{
    public const string None = "none";
    public static readonly string[] Values = ["none", "rtpopus", "rtpopus2", "rtpopus3"];
    public const int TimingMax = 60;

    public static bool IsValidKey(string key) => key.Length == 64 && key.All(Uri.IsHexDigit);

    public static string GenerateKey() => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
}

public static class TunnelTransport
{
    public const string None = "none";
    public const string WireGuard = "wireguard";
}

/// <summary>Клиентские параметры сервера. Имена ключей совпадают с Android ServerJson и macOS.</summary>
public sealed record ClientConfig
{
    public string ServerAddress { get; set; } = "";
    public string CallLink { get; set; } = "";
    public List<string> CallLinks { get; set; } = [];
    public List<string> OkCallLinks { get; set; } = [];
    public List<string> TelemostCallLinks { get; set; } = [];
    public List<string> WorkspaceCallLinks { get; set; } = [];
    /// <summary>Сервис реле. У прямого режима не уходит в ядро.</summary>
    public string ProviderOrigin { get; set; } = Core.ProviderOrigin.Vk;
    public string LinkMode { get; set; } = VkLinkMode.Single;
    public int ParallelLinkLimit { get; set; } = 1;
    public string TelemostPerf { get; set; } = Core.TelemostPerf.Balanced;
    public string Provider { get; set; } = Core.Provider.Relay;
    public int Threads { get; set; } = 12;
    public int StreamsPerCred { get; set; } = 12;
    public bool UseUdp { get; set; }
    public bool ManualCaptcha { get; set; }
    public bool DebugMode { get; set; }
    public bool UseCarrierDns { get; set; } = true;
    public string DnsMode { get; set; } = "auto";
    public string CustomDns { get; set; } = "";
    public bool MagicSwitch { get; set; }
    public string MagicTurn { get; set; } = "";
    public string TunnelTransport { get; set; } = Core.TunnelTransport.None;
    public string WireGuardConfig { get; set; } = "";
    public string ClientId { get; set; } = "";
    /// <summary>Профиль маршрутов сервера; null - общий.</summary>
    public string? RoutingProfileId { get; set; }

    [JsonIgnore]
    public bool WireGuardActive => TunnelTransport == Core.TunnelTransport.WireGuard && !string.IsNullOrWhiteSpace(WireGuardConfig);

    /// <summary>Как optX у Android: непонятное значение - значение по умолчанию.</summary>
    internal void Normalize()
    {
        ServerAddress ??= ""; CallLink ??= ""; CustomDns ??= ""; MagicTurn ??= ""; WireGuardConfig ??= ""; ClientId ??= "";
        CallLinks ??= []; OkCallLinks ??= []; TelemostCallLinks ??= []; WorkspaceCallLinks ??= [];
        var wire = Core.ProviderOrigin.FromWire(Provider);
        if (Provider != Core.Provider.Direct)
        {
            Provider = Core.Provider.Relay;
            if (wire is not null) ProviderOrigin = wire;
        }
        ProviderOrigin = Core.ProviderOrigin.Normalize(ProviderOrigin);
        LinkMode = VkLinkMode.Normalize(LinkMode);
        TelemostPerf = Core.TelemostPerf.Normalize(TelemostPerf);
        ParallelLinkLimit = Math.Max(ParallelLinkLimit, 1);
        if (DnsMode is not ("auto" or "plain" or "doh")) DnsMode = "auto";
        if (TunnelTransport != Core.TunnelTransport.WireGuard) TunnelTransport = Core.TunnelTransport.None;
    }

    public bool IsRelay => Provider != Core.Provider.Direct;

    public string? RequiredAccount =>
        IsRelay && Core.ProviderOrigin.NeedsAccount(ProviderOrigin) ? ProviderOrigin : null;

    public IReadOnlyList<string> CallLinksFor(string origin)
    {
        IEnumerable<string> raw = Core.ProviderOrigin.Normalize(origin) switch
        {
            Core.ProviderOrigin.Ok => OkCallLinks,
            Core.ProviderOrigin.Telemost => TelemostCallLinks,
            Core.ProviderOrigin.Workspace => WorkspaceCallLinks,
            _ => CallLinks.Count == 0 ? [CallLink] : CallLinks,
        };
        return raw.Select(s => (s ?? "").Trim()).Where(s => s.Length > 0).ToArray();
    }

    public IReadOnlyList<string> SavedCallLinks() => CallLinksFor(ProviderOrigin);

    public List<string> EditorLinks()
    {
        var origin = Core.ProviderOrigin.Normalize(ProviderOrigin);
        var raw = origin switch
        {
            Core.ProviderOrigin.Ok => OkCallLinks,
            Core.ProviderOrigin.Telemost => TelemostCallLinks.Take(1).ToList(),
            Core.ProviderOrigin.Workspace => WorkspaceCallLinks,
            _ => CallLinks.Count == 0 ? [CallLink] : CallLinks,
        };
        return raw.Count == 0 ? [""] : [.. raw];
    }

    public void SetCallLinks(IReadOnlyList<string> links, string origin)
    {
        var stored = links.ToList();
        switch (Core.ProviderOrigin.Normalize(origin))
        {
            case Core.ProviderOrigin.Ok: OkCallLinks = stored; break;
            case Core.ProviderOrigin.Telemost: TelemostCallLinks = stored.Where(s => !string.IsNullOrWhiteSpace(s)).Take(1).ToList(); break;
            case Core.ProviderOrigin.Workspace: WorkspaceCallLinks = stored; break;
            default:
                CallLinks = stored;
                CallLink = stored.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim() ?? "";
                break;
        }
        ParallelLinkLimit = Math.Min(ParallelLinkLimit, Math.Max(stored.Count, 1));
    }

    public void PlaceCallLinksByDomain(IReadOnlyList<string> links, string fallback, bool replacing = true)
    {
        fallback = Core.ProviderOrigin.Normalize(fallback);
        var groups = new Dictionary<string, List<string>>();
        var order = new List<string>();
        foreach (var link in links)
        {
            if (Core.ProviderOrigin.IsForeign(link)) continue;
            var origin = Core.ProviderOrigin.From(link) ?? fallback;
            if (!groups.ContainsKey(origin)) { groups[origin] = []; order.Add(origin); }
            groups[origin].Add(link);
        }
        foreach (var origin in order)
        {
            var mine = groups[origin];
            var kept = origin == fallback && replacing ? [] : CallLinksFor(origin).ToList();
            SetCallLinks(origin == Core.ProviderOrigin.Telemost ? mine : [.. kept, .. mine.Where(l => !kept.Contains(l))], origin);
        }
        if (replacing && !groups.ContainsKey(fallback)) SetCallLinks([], fallback);
        ProviderOrigin = CallLinksFor(fallback).Count > 0 ? fallback : order.FirstOrDefault() ?? fallback;
    }

    public string[] LinksSentToCore(int fallbackIndex = 0)
    {
        var links = SavedCallLinks();
        if (links.Count == 0) return [""];
        if (!Core.ProviderOrigin.AllowsManyLinks(ProviderOrigin)) return [links[0]];
        return VkLinkMode.Normalize(LinkMode) switch
        {
            VkLinkMode.Parallel => [.. links.Take(Math.Min(Math.Max(ParallelLinkLimit, 1), links.Count))],
            VkLinkMode.Fallback => [links[Math.Clamp(fallbackIndex, 0, links.Count - 1)]],
            _ => [links[0]],
        };
    }
}

public sealed record ServerOpts
{
    public string ObfProfile { get; set; } = Core.ObfProfile.None;
    public string ObfKey { get; set; } = "";
    public int ObfTimingMs { get; set; }
    public string ProxyMode { get; set; } = "udp";

    [JsonIgnore]
    public bool ObfEnabled => ObfProfile != Core.ObfProfile.None;

    internal void Normalize()
    {
        ObfKey ??= "";
        if (!Core.ObfProfile.Values.Contains(ObfProfile)) ObfProfile = Core.ObfProfile.None;
        ObfTimingMs = Math.Clamp(ObfTimingMs, 0, Core.ObfProfile.TimingMax);
        ProxyMode ??= "udp";
    }
}

public sealed record Server
{
    public string Id { get; set; } = Guid.NewGuid().ToString().ToUpperInvariant();
    public string Name { get; set; } = "";
    public ClientConfig Client { get; set; } = new();
    public ServerOpts Opts { get; set; } = new();

    internal void Normalize()
    {
        if (string.IsNullOrEmpty(Id)) Id = Guid.NewGuid().ToString().ToUpperInvariant();
        Name ??= "";
        Client ??= new();
        Opts ??= new();
        Client.Normalize();
        Opts.Normalize();
    }

    /// <summary>Глубокая копия: записи изменяемые, а правка в форме не должна задевать сохранённый список.</summary>
    public Server Copy() => this with
    {
        Client = Client with
        {
            CallLinks = [.. Client.CallLinks ?? []],
            OkCallLinks = [.. Client.OkCallLinks ?? []],
            TelemostCallLinks = [.. Client.TelemostCallLinks ?? []],
            WorkspaceCallLinks = [.. Client.WorkspaceCallLinks ?? []],
        },
        Opts = Opts with { },
    };
}

public sealed class ServersFile
{
    public List<Server> List { get; set; } = [];
    public string? ActiveId { get; set; }

    [JsonIgnore]
    public Server? Active => List.FirstOrDefault(s => s.Id == ActiveId);

    public void Add(Server server, bool activate)
    {
        List.Add(server);
        if (activate || Active is null) ActiveId = server.Id;
    }

    public void Remove(string id)
    {
        List.RemoveAll(s => s.Id == id);
        if (Active is null) ActiveId = List.FirstOrDefault()?.Id;
    }

    public Server? Clone(string id)
    {
        var source = List.FirstOrDefault(s => s.Id == id);
        if (source is null) return null;
        var copy = source.Copy() with { Id = Guid.NewGuid().ToString().ToUpperInvariant(), Name = source.Name + " (копия)" };
        List.Add(copy);
        return copy;
    }

    public void Rename(string id, string name)
    {
        var trimmed = name.Trim();
        var i = List.FindIndex(s => s.Id == id);
        if (trimmed.Length == 0 || i < 0) return;
        List[i].Name = trimmed;
    }

    public void Update(Server server)
    {
        var i = List.FindIndex(s => s.Id == server.Id);
        if (i >= 0) List[i] = server;
    }

    internal void Normalize()
    {
        List ??= [];
        List.RemoveAll(s => s is null);
        foreach (var s in List) s.Normalize();
    }
}

public sealed record AppSettings
{
    public bool UnsafeStreamLimits { get; set; }
    public string CloseAction { get; set; } = "ask";
    public bool Socks5Mode { get; set; }
    public Socks5Settings Socks5 { get; set; } = new();
    public string Theme { get; set; } = "system";
    public bool DisableAnimations { get; set; }
    public bool CompactMode { get; set; }
    public string Language { get; set; } = "system";
    public bool PrivacyMode { get; set; }
    public bool AdvancedCaptcha { get; set; } = true;
    public bool AutoConnect { get; set; }
    public bool LaunchAtLogin { get; set; }
    public bool DebugScreen { get; set; }
    public string TunStack { get; set; } = "mixed";
    /// <summary>Где показывать ручную капчу: "window" - окно приложения, "browser" - браузер.</summary>
    public string CaptchaTarget { get; set; } = "window";
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Иконка приложения: standard - синяя, black - чёрная OLED, x - чёрная с буквой X.</summary>
    public string AppIcon { get; set; } = "x";
    /// <summary>Разовое предложение подписаться на Telegram-канал уже показано.</summary>
    public bool TelegramPromptShown { get; set; }
    /// <summary>Прошлую сессию пользователь не выключал сам - основание для автоподключения.</summary>
    public bool WasConnected { get; set; }

    internal void Normalize()
    {
        Socks5 ??= new();
        Socks5.Normalize();
        if (Theme is not ("system" or "light" or "dark")) Theme = "system";
        if (Language is not ("system" or "ru" or "en")) Language = "system";
        if (TunStack is not ("system" or "gvisor" or "mixed")) TunStack = "mixed";
        if (CaptchaTarget != "browser") CaptchaTarget = "window";
        if (AppIcon is not ("standard" or "black" or "x")) AppIcon = "x";
    }
}

public static class AutoConnect
{
    /// <summary>Подключаться при запуске, только если прошлую сессию оборвал не пользователь.</summary>
    public static bool ShouldConnect(AppSettings settings, bool hasActiveServer) =>
        settings.AutoConnect && settings.WasConnected && hasActiveServer;
}
