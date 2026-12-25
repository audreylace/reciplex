using System.Net;
using Reciplex.Server.AccessControl.Authentication;
using Reciplex.Server.AccessControl.Options;

namespace Tests.Reciplex.Server.AccessControl.Authentication;

public sealed class OidcOverrideBackchannelRoutingHandlerTests
{
    [Fact]
    public async Task SendAsync_MatchingOrigin_RewritesRequestToOverrideAuthority()
    {
        CapturingHandler inner = new();
        using HttpMessageInvoker invoker = CreateInvoker(CreateOptions(), inner);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "https://idp.example.com/realms/test/.well-known/openid-configuration?x=1%202"
        );
        request.Headers.Host = "attacker.example";

        using HttpResponseMessage response = await invoker.SendAsync(
            request,
            CancellationToken.None
        );

        Assert.Equal(1, inner.CallCount);
        Assert.NotNull(inner.Request);
        Assert.Equal(
            "http://pocketid:1411/realms/test/.well-known/openid-configuration?x=1%202",
            inner.Request.RequestUri?.AbsoluteUri
        );
        Assert.Equal("idp.example.com", inner.Request.Headers.Host);
    }

    [Fact]
    public async Task SendAsync_AuthorityWithNonDefaultPort_SetsHostHeader()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.Authority = "https://idp.example.com:8443";
        CapturingHandler inner = new();
        using HttpMessageInvoker invoker = CreateInvoker(options, inner);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "https://idp.example.com:8443/.well-known/openid-configuration"
        );

        await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(
            "http://pocketid:1411/.well-known/openid-configuration",
            inner.Request?.RequestUri?.AbsoluteUri
        );
        Assert.Equal("idp.example.com:8443", inner.Request?.Headers.Host);
    }

    [Fact]
    public async Task SendAsync_DefaultPortInRequestUri_MatchesOrigin()
    {
        CapturingHandler inner = new();
        using HttpMessageInvoker invoker = CreateInvoker(CreateOptions(), inner);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "https://idp.example.com:443/.well-known/openid-configuration"
        );

        await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(1, inner.CallCount);
        Assert.Equal(
            "http://pocketid:1411/.well-known/openid-configuration",
            inner.Request?.RequestUri?.AbsoluteUri
        );
    }

    [Theory]
    [InlineData("http://idp.example.com/path")]
    [InlineData("https://evil.example.com/path")]
    [InlineData("https://idp.example.com.evil.test/path")]
    [InlineData("https://idp.example.com:8443/path")]
    public async Task SendAsync_NonMatchingOrigin_ThrowsInvalidOperationException(string requestUri)
    {
        CapturingHandler inner = new();
        using HttpMessageInvoker invoker = CreateInvoker(CreateOptions(), inner);
        using HttpRequestMessage request = new(HttpMethod.Get, requestUri);
        request.Headers.Host = "original.example";

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            invoker.SendAsync(request, CancellationToken.None)
        );

        Assert.Equal(0, inner.CallCount);
        Assert.Equal(requestUri, request.RequestUri?.AbsoluteUri);
        Assert.Equal("original.example", request.Headers.Host);
    }

    [Fact]
    public async Task SendAsync_RelativeRequestUri_ThrowsInvalidOperationException()
    {
        CapturingHandler inner = new();
        using HttpMessageInvoker invoker = CreateInvoker(CreateOptions(), inner);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            new Uri("/relative", UriKind.Relative)
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            invoker.SendAsync(request, CancellationToken.None)
        );

        Assert.Equal(0, inner.CallCount);
    }

    [Fact]
    public async Task SendAsync_MissingRequestUri_ThrowsInvalidOperationException()
    {
        CapturingHandler inner = new();
        using HttpMessageInvoker invoker = CreateInvoker(CreateOptions(), inner);
        using HttpRequestMessage request = new();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            invoker.SendAsync(request, CancellationToken.None)
        );

        Assert.Equal(0, inner.CallCount);
    }

    [Fact]
    public async Task SendAsync_RedirectResponse_ReturnsRedirectWithoutFollowing()
    {
        CapturingHandler inner = new()
        {
            Response = new HttpResponseMessage(HttpStatusCode.Found)
            {
                Headers = { Location = new Uri("https://evil.example/redirect") },
            },
        };
        using HttpMessageInvoker invoker = CreateInvoker(CreateOptions(), inner);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "https://idp.example.com/.well-known/openid-configuration"
        );

        using HttpResponseMessage response = await invoker.SendAsync(
            request,
            CancellationToken.None
        );

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(1, inner.CallCount);
        Assert.Equal(
            "http://pocketid:1411/.well-known/openid-configuration",
            inner.Request?.RequestUri?.AbsoluteUri
        );
    }

    private static ReciplexOpenIdConnectOptions CreateOptions()
    {
        return new ReciplexOpenIdConnectOptions
        {
            Enable = true,
            Authority = "https://idp.example.com",
            BackChannelHostOverride = "http://pocketid:1411",
            InsecureDisableHttps = true,
        };
    }

    private static HttpMessageInvoker CreateInvoker(
        ReciplexOpenIdConnectOptions options,
        HttpMessageHandler inner
    )
    {
        return new HttpMessageInvoker(
            new OidcOverrideBackChannelRoutingHandler(
                new Uri(options.Authority, UriKind.Absolute),
                new Uri(options.BackChannelHostOverride, UriKind.Absolute),
                inner
            )
        );
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public int CallCount { get; private set; }

        public HttpResponseMessage Response { get; init; } = new(HttpStatusCode.OK);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            CallCount++;
            Request = request;
            return Task.FromResult(Response);
        }
    }
}
