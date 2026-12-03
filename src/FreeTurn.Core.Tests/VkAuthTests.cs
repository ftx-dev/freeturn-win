using System.Net;
using System.Text;
using FreeTurn.Core;

namespace FreeTurn.Core.Tests;

public class VkAuthTests
{
    const string Session = "remixsid=sid; p=token";

    [Fact]
    public void CookieHeaderNeedsRemixSidFromVk()
    {
        Assert.Null(VkSession.CookieHeader([("p", "token", ".login.vk.ru")]));
        Assert.Null(VkSession.CookieHeader([("remixsid", "sid", "example.com")]));
        Assert.Equal("remixsid=ru; p=tok", VkSession.CookieHeader([
            ("remixsid", "com", ".vk.com"),
            ("remixsid", "ru", ".vk.ru"),
            ("p", "tok", ".login.vk.ru"),
            ("skip", "x", "example.com"),
        ]));
    }

    [Fact]
    public void SessionFileRoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ft-vk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(VkSession.HasAccount(dir));
            VkSession.Save(dir, "not-a-session", "ua");
            Assert.False(File.Exists(VkSession.PathFor(dir)));
            VkSession.Save(dir, Session, VkSession.DesktopUserAgent);
            Assert.True(VkSession.HasAccount(dir));
            var loaded = VkSession.Load(dir);
            Assert.Equal(Session, loaded?.Cookies);
            Assert.Equal(VkSession.DesktopUserAgent, loaded?.UserAgent);
            var text = File.ReadAllText(VkSession.PathFor(dir));
            Assert.Contains("\"cookies\"", text, StringComparison.Ordinal);
            Assert.Contains("\"ua\"", text, StringComparison.Ordinal);
            VkSession.Clear(dir);
            Assert.False(VkSession.HasAccount(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ReadsWebToken()
    {
        Assert.Equal("minted", VkAuth.AccessTokenFromWebToken("""{"data":{"access_token":"minted"}}"""));
        Assert.Null(VkAuth.AccessTokenFromWebToken("""{"error":"no"}"""));
        Assert.Null(VkAuth.AccessTokenFromWebToken("not-json"));
    }

    [Fact]
    public void ParsesJoinLinkWithoutRewritingIt()
    {
        var outcome = VkAuth.ParseStartResponse("""{"response":{"join_link":"https://vk.ru/call/join/own"}}""");
        Assert.Equal(VkCallStatus.Created, outcome.Status);
        Assert.Equal("https://vk.ru/call/join/own", outcome.JoinLink);
    }

    [Fact]
    public void ExpiredSessionIsErrorFive()
    {
        var outcome = VkAuth.ParseStartResponse("""{"error":{"error_code":5,"error_msg":"User authorization failed"}}""");
        Assert.True(outcome.SessionExpired);
        Assert.Equal("User authorization failed", outcome.ErrorMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("""{"response":{}}""")]
    [InlineData("""{"response":{"join_link":""}}""")]
    public void MalformedStartResponse(string json) =>
        Assert.Equal(VkCallStatus.Malformed, VkAuth.ParseStartResponse(json).Status);

    [Fact]
    public async Task FallsThroughToVkComWhenVkRuIsDown()
    {
        var handler = new ScriptedHandler();
        handler.When("api.vk.ru", () => throw new HttpRequestException("down"));
        handler.When("api.vk.com", () => Json("""{"response":{"join_link":"https://vk.com/call/join/x"}}"""));
        handler.When("login.vk.ru", () => Json("""{"data":{"access_token":"minted"}}"""));
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), Session);
        Assert.Equal("https://vk.com/call/join/x", outcome.JoinLink);
        Assert.Equal(["login.vk.ru", "api.vk.ru", "api.vk.com"], handler.Hosts);
        Assert.All(handler.Uris, u => Assert.DoesNotContain("minted", u.AbsoluteUri, StringComparison.Ordinal));
        Assert.Contains(Session, handler.CookieHeaders[0], StringComparison.Ordinal);
        Assert.Contains("access_token=minted", handler.Bodies[1], StringComparison.Ordinal);
        Assert.Contains("v=5.276", handler.Bodies[1], StringComparison.Ordinal);
        Assert.Contains("app_id=6287487", handler.Bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task VkErrorStopsTheHostWalk()
    {
        var handler = new ScriptedHandler();
        handler.When("login.vk.ru", () => Json("""{"data":{"access_token":"minted"}}"""));
        handler.When("api.vk.ru", () => Json("""{"error":{"error_code":15,"error_msg":"Access denied"}}"""));
        handler.When("api.vk.com", () => throw new InvalidOperationException("must not be called"));
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), Session);
        Assert.Equal(VkCallStatus.Rejected, outcome.Status);
        Assert.Equal(15, outcome.ErrorCode);
        Assert.Equal(["login.vk.ru", "api.vk.ru"], handler.Hosts);
    }

    [Fact]
    public async Task HttpFailureThenNoBodyIsUnreachable()
    {
        var handler = new ScriptedHandler();
        handler.When("login.vk.ru", () => Json("""{"data":{"access_token":"minted"}}"""));
        handler.When("api.vk.ru", () => new HttpResponseMessage(HttpStatusCode.BadGateway));
        handler.When("api.vk.com", () => throw new HttpRequestException("reset"));
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), Session);
        Assert.Equal(VkCallStatus.Unreachable, outcome.Status);
    }

    [Fact]
    public async Task RejectedWebTokenDoesNotCallTheApi()
    {
        var handler = new ScriptedHandler();
        handler.When("login.vk.ru", () => Json("""{"error":"no"}"""));
        handler.When("api.vk.ru", () => throw new InvalidOperationException("must not be called"));
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), Session);
        Assert.True(outcome.SessionExpired);
        Assert.Equal(["login.vk.ru"], handler.Hosts);
    }

    [Fact]
    public async Task MissingRemixSidDoesNotTouchTheNetwork()
    {
        var handler = new ScriptedHandler();
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), "p=only");
        Assert.True(outcome.SessionExpired);
        Assert.Empty(handler.Hosts);
    }

    sealed class ScriptedHandler : HttpMessageHandler
    {
        readonly Dictionary<string, Func<HttpResponseMessage>> scripts = [];
        public List<string> Hosts { get; } = [];
        public List<Uri> Uris { get; } = [];
        public List<string> Bodies { get; } = [];
        public List<string> CookieHeaders { get; } = [];

        public void When(string host, Func<HttpResponseMessage> response) => scripts[host] = response;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Hosts.Add(request.RequestUri!.Host);
            Uris.Add(request.RequestUri);
            CookieHeaders.Add(request.Headers.TryGetValues("Cookie", out var cookies) ? string.Join("; ", cookies) : "");
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return scripts[request.RequestUri.Host]();
        }
    }

    static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
