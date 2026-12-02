using System.Net;
using System.Text;
using FreeTurn.Core;

namespace FreeTurn.Core.Tests;

public class VkAuthTests
{
    [Fact]
    public void AuthorizeUrlIsTheDesktopVkLogin()
    {
        Assert.Contains("client_id=7793118", VkAuth.AuthorizeUrl, StringComparison.Ordinal);
        Assert.Contains("scope=video", VkAuth.AuthorizeUrl, StringComparison.Ordinal);
        Assert.Contains("redirect_uri=https://oauth.vk.com/blank.html", VkAuth.AuthorizeUrl, StringComparison.Ordinal);
        Assert.Contains("response_type=token", VkAuth.AuthorizeUrl, StringComparison.Ordinal);
        Assert.Contains("display=page", VkAuth.AuthorizeUrl, StringComparison.Ordinal);
        Assert.DoesNotContain("access_token=", VkAuth.AuthorizeUrl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://oauth.vk.com/blank.html#access_token=abc.def&expires_in=0&user_id=1", "abc.def")]
    [InlineData("https://oauth.vk.ru/blank.html#expires_in=0&access_token=tok", "tok")]
    [InlineData("https://oauth.vk.com/blank.html?access_token=from-query", "from-query")]
    [InlineData("https://oauth.vk.com/blank.html#access_token=a%2Fb%20c", "a/b c")]
    public void ReadsAccessToken(string url, string token) => Assert.Equal(token, VkAuth.AccessTokenFromUrl(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://oauth.vk.com/blank.html")]
    [InlineData("https://oauth.vk.com/blank.html#access_token=")]
    [InlineData("https://id.vk.ru/auth")]
    public void IgnoresPagesWithoutToken(string? url) => Assert.Null(VkAuth.AccessTokenFromUrl(url));

    [Fact]
    public void SilentTokenAsksForAnotherAuthorizePass()
    {
        Assert.True(VkAuth.IsSilentTokenUrl("https://oauth.vk.com/blank.html#payload=%7B%22silent_token%22%3A%22x%22%7D"));
        Assert.False(VkAuth.IsSilentTokenUrl("https://oauth.vk.com/blank.html#access_token=real&silent_token=ignored"));
        Assert.False(VkAuth.IsSilentTokenUrl(VkAuth.AuthorizeUrl));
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
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), "secret-token");
        Assert.Equal("https://vk.com/call/join/x", outcome.JoinLink);
        Assert.Equal(["api.vk.ru", "api.vk.com"], handler.Hosts);
        Assert.All(handler.Uris, u => Assert.DoesNotContain("secret-token", u.AbsoluteUri, StringComparison.Ordinal));
        Assert.All(handler.Bodies, b => Assert.Contains("access_token=secret-token", b, StringComparison.Ordinal));
    }

    [Fact]
    public async Task VkErrorStopsTheHostWalk()
    {
        var handler = new ScriptedHandler();
        handler.When("api.vk.ru", () => Json("""{"error":{"error_code":15,"error_msg":"Access denied"}}"""));
        handler.When("api.vk.com", () => throw new InvalidOperationException("must not be called"));
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), "tok");
        Assert.Equal(VkCallStatus.Rejected, outcome.Status);
        Assert.Equal(15, outcome.ErrorCode);
        Assert.Equal(["api.vk.ru"], handler.Hosts);
    }

    [Fact]
    public async Task HttpFailureThenNoBodyIsUnreachable()
    {
        var handler = new ScriptedHandler();
        handler.When("api.vk.ru", () => new HttpResponseMessage(HttpStatusCode.BadGateway));
        handler.When("api.vk.com", () => throw new HttpRequestException("reset"));
        var outcome = await VkAuth.StartCallAsync(new HttpClient(handler), "tok");
        Assert.Equal(VkCallStatus.Unreachable, outcome.Status);
    }

    sealed class ScriptedHandler : HttpMessageHandler
    {
        readonly Dictionary<string, Func<HttpResponseMessage>> scripts = [];
        public List<string> Hosts { get; } = [];
        public List<Uri> Uris { get; } = [];
        public List<string> Bodies { get; } = [];

        public void When(string host, Func<HttpResponseMessage> response) => scripts[host] = response;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Hosts.Add(request.RequestUri!.Host);
            Uris.Add(request.RequestUri);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            return scripts[request.RequestUri.Host]();
        }
    }

    static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
