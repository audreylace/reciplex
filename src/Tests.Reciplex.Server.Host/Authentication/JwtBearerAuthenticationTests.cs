using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Antiforgery;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.AccessControl.Metadata;
using Reciplex.Server.Host;
using Reciplex.Server.Host.Models;
using Reciplex.Server.Mcp;
using Reciplex.Server.SearchExporter.Options;

namespace Tests.Reciplex.Server.Host.Authentication;

public sealed class JwtBearerAuthenticationTests
{
    private const string Authority = "https://idp.example.com";
    private const string Audience = "https://reciplex.example.com/api/v1/mcp";
    private const string Subject = "subject";

    private static readonly RsaSecurityKey SigningKey = CreateSigningKey();

    [Fact]
    public async Task Authenticate_SpaceDelimitedScopeClaims_AllowsRequest()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(spaceDelimitedScopes: "api books:read users:read");

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read,users:read",
            token
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_JwtWithPartialScope_ReturnsForbiddenWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.Api, Scopes.BooksRead]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read,books:write",
            token
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        string challenge = string.Join(" ", response.Headers.WwwAuthenticate);
        Assert.Contains("Bearer", challenge, StringComparison.Ordinal);
        Assert.Contains("insufficient_scope", challenge, StringComparison.Ordinal);
        Assert.Contains("scope=\"books:read books:write\"", challenge, StringComparison.Ordinal);
        Assert.Contains(
            "resource_metadata=\"https://reciplex.example.com/.well-known/oauth-protected-resource\"",
            challenge,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Authenticate_JwtWithoutRequiredScope_ReturnsForbiddenWithScopeChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.Api]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read",
            token
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(
            "scope=\"books:read\"",
            string.Join(" ", response.Headers.WwwAuthenticate),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Authenticate_JwtWithApiScope_AllowsApiScopePolicy()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.Api, Scopes.BooksRead]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/api-scope",
            token
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_JwtWithoutApiScope_ReturnsForbiddenWithApiScopeChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.Mcp, Scopes.BooksRead]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/api-scope",
            token
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        string challenge = string.Join(" ", response.Headers.WwwAuthenticate);
        Assert.Contains("insufficient_scope", challenge, StringComparison.Ordinal);
        Assert.Contains("scope=\"api\"", challenge, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Authenticate_CookieWithApiScope_AllowsApiScopePolicy()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.Api, Scopes.BooksRead);

        HttpResponseMessage response = await host.Client.GetAsync("/api/v1/test/api-scope");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_CookieWithoutApiScope_ReturnsForbiddenFromApiScopePolicy()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksRead);

        HttpResponseMessage response = await host.Client.GetAsync("/api/v1/test/api-scope");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_MissingCredentials_ReturnsCookieUnauthorized()
    {
        await using TestHost host = await TestHost.StartAsync();

        HttpResponseMessage response = await host.Client.GetAsync(
            "/api/v1/test/protected?required=books:read"
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Authenticate_MalformedBearerToken_ReturnsUnauthorizedWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read",
            "not-a-jwt"
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
        string challenge = string.Join(" ", response.Headers.WwwAuthenticate);
        Assert.Contains("error=", challenge, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer,", challenge, StringComparison.Ordinal);
        Assert.Contains(
            "resource_metadata=\"https://reciplex.example.com/.well-known/oauth-protected-resource\"",
            challenge,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task MapProtectedResourceMetadata_JwtDisabled_ReturnsNotFound()
    {
        await using TestHost host = await TestHost.StartAsync(jwtEnabled: false);

        HttpResponseMessage response = await host.Client.GetAsync(
            ProtectedResourceMetadataEndpoint.Path
        );

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_BearerTokenWithJwtDisabled_ReturnsUnauthorizedWithoutBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync(jwtEnabled: false);
        string token = CreateToken(scopes: [Scopes.BooksRead]);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read"
        );
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Authenticate_BearerTokenWithCookieAndJwtDisabled_ReturnsUnauthorized()
    {
        await using TestHost host = await TestHost.StartAsync(jwtEnabled: false);
        await SignInCookieAsync(host.Client, Scopes.BooksRead);
        string token = CreateToken(scopes: [Scopes.BooksRead]);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read"
        );
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MapProtectedResourceMetadata_JwtEnabled_ReturnsMetadata()
    {
        await using TestHost host = await TestHost.StartAsync();

        string metadata = await host.Client.GetStringAsync(ProtectedResourceMetadataEndpoint.Path);
        using JsonDocument document = JsonDocument.Parse(metadata);
        JsonElement root = document.RootElement;

        Assert.Equal(Audience, root.GetProperty("resource").GetString());
        Assert.Equal(
            "https://idp.example.com",
            root.GetProperty("authorization_servers")[0].GetString()
        );
        Assert.Equal("header", root.GetProperty("bearer_methods_supported")[0].GetString());
        Assert.Equal(
            Scopes.Supported,
            [
                .. root.GetProperty("scopes_supported")
                    .EnumerateArray()
                    .Select(element => element.GetString()!),
            ]
        );
    }

    [Fact]
    public async Task MapProtectedResourceMetadata_ResourcePath_ReturnsMetadata()
    {
        await using TestHost host = await TestHost.StartAsync();

        string metadata = await host.Client.GetStringAsync(
            $"{ProtectedResourceMetadataEndpoint.Path}{McpEndpointExtensions.Path}"
        );
        using JsonDocument document = JsonDocument.Parse(metadata);
        JsonElement root = document.RootElement;

        Assert.Equal(Audience, root.GetProperty("resource").GetString());
    }

    [Fact]
    public async Task Authenticate_ExpiredToken_ReturnsUnauthorizedWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(
            expires: DateTime.UtcNow.AddMinutes(-10),
            scopes: [Scopes.BooksRead]
        );

        await AssertRejectedAsync(host, token);
    }

    [Fact]
    public async Task Authenticate_WrongAudience_ReturnsUnauthorizedWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(audience: "other-api", scopes: [Scopes.BooksRead]);

        await AssertRejectedAsync(host, token);
    }

    [Fact]
    public async Task Authenticate_WrongIssuer_ReturnsUnauthorizedWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(
            issuer: "https://other-idp.example.com",
            scopes: [Scopes.BooksRead]
        );

        await AssertRejectedAsync(host, token);
    }

    [Fact]
    public async Task Authenticate_SymmetricAlgorithmToken_ReturnsUnauthorizedWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        byte[] keyBytes = Encoding.UTF8.GetBytes("a-symmetric-signing-key-with-enough-bytes");
        var key = new SymmetricSecurityKey(keyBytes) { KeyId = "test-key" };
        string token = CreateToken(
            scopes: [Scopes.BooksRead],
            algorithm: SecurityAlgorithms.HmacSha256,
            signingKey: key
        );

        await AssertRejectedAsync(host, token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Authenticate_JwtInCookie_ReturnsUnauthorizedWithoutBearerChallenge(
        bool jwtEnabled
    )
    {
        await using TestHost host = await TestHost.StartAsync(jwtEnabled: jwtEnabled);
        string token = CreateToken(scopes: [Scopes.BooksRead]);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read"
        );
        request.Headers.TryAddWithoutValidation("Cookie", $"{host.CookieName}={token}");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Authenticate_InvalidBearerWithValidCookie_ReturnsUnauthorizedWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksRead);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read",
            "not-a-jwt"
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Authenticate_ValidBearerWithCookie_ReturnsForbiddenForBearerScopes()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksRead);
        string token = CreateToken(scopes: [Scopes.Api, Scopes.BooksRead]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read,books:write",
            token
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_JwtBearer_AllowsMutation()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.Api, Scopes.BooksWrite]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/test/antiforgery",
            token
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_CookieWithoutToken_ReturnsBadRequest()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.Api, Scopes.BooksWrite);

        HttpResponseMessage response = await host.Client.PostAsync(
            "/api/v1/test/antiforgery",
            null
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_CookieWithToken_AllowsMutation()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.Api, Scopes.BooksWrite);
        string xsrfToken = await host.GetXsrfTokenAsync();
        using HttpRequestMessage request = new(
            HttpMethod.Post,
            "/api/v1/test/antiforgery"
        );
        request.Headers.Add("X-XSRF-TOKEN", xsrfToken);

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_InvalidBearerWithCookie_ReturnsUnauthorized()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.Api, Scopes.BooksWrite);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/test/antiforgery",
            "not-a-jwt"
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task AssertRejectedAsync(TestHost host, string token)
    {
        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/api/v1/test/protected?required=books:read",
            token
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string requestUri,
        string token
    )
    {
        using HttpRequestMessage request = new(method, requestUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private static async Task SignInCookieAsync(HttpClient client, params string[] scopes)
    {
        string query = Uri.EscapeDataString(string.Join(',', scopes));
        HttpResponseMessage response = await client.GetAsync($"/api/v1/test/login?scopes={query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static string CreateToken(
        string issuer = Authority,
        string audience = Audience,
        DateTime? expires = null,
        string[]? scopes = null,
        string? spaceDelimitedScopes = null,
        string algorithm = SecurityAlgorithms.RsaSha256,
        SecurityKey? signingKey = null
    )
    {
        List<Claim> claims = [new(JwtRegisteredClaimNames.Sub, Subject)];
        if (scopes is not null)
        {
            claims.AddRange(scopes.Select(scope => new Claim(Scopes.ClaimType, scope)));
        }

        if (spaceDelimitedScopes is not null)
        {
            claims.Add(new Claim(Scopes.ClaimType, spaceDelimitedScopes));
        }

        JwtPayload payload = new(
            issuer,
            audience,
            claims,
            notBefore: null,
            expires: expires ?? DateTime.UtcNow.AddMinutes(5)
        );

        SigningCredentials credentials = new(signingKey ?? SigningKey, algorithm);
        JwtHeader header = new(credentials);
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(header, payload));
    }

    private static RsaSecurityKey CreateSigningKey()
    {
        return new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-key" };
    }

    private sealed class TestHost : IAsyncDisposable
    {
        private readonly WebApplicationFactory<Program> _factory;

        private TestHost(WebApplicationFactory<Program> factory, HttpClient client)
        {
            _factory = factory;
            Client = client;
        }

        public HttpClient Client { get; }

        public string CookieName =>
            _factory
                .Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme)
                .Cookie.Name
            ?? $"{CookieAuthenticationDefaults.CookiePrefix}{CookieAuthenticationDefaults.AuthenticationScheme}";

        public static Task<TestHost> StartAsync(bool jwtEnabled = true)
        {
            WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    Program.EnableTesting(builder);
                    builder.UseSetting("Logging:LogLevel:Default", "Warning");
                    builder.UseSetting("Reciplex:DataProtection:InsecureDisableEncryption", "true");
                    builder.UseSetting("Reciplex:Oidc:Enable", "true");
                    builder.UseSetting("Reciplex:Oidc:Authority", Authority);
                    builder.UseSetting("Reciplex:Oidc:InsecureDisableHttps", "false");
                    builder.UseSetting("Reciplex:OidcSecrets:ClientId", "reciplex-browser");
                    builder.UseSetting("Reciplex:OidcSecrets:ClientSecret", "secret");
                    builder.UseSetting("Reciplex:Jwt:Enable", jwtEnabled ? "true" : "false");
                    builder.UseSetting("Reciplex:Oidc:Audience", Audience);
                    builder.UseSetting("Reciplex:Routing:Domain", "https://reciplex.example.com");
                    builder.UseSetting("Reciplex:Routing:InsecureTrustProxy", "true");
                    builder.UseSetting("Reciplex:Sqlite:Enable", "false");
                    builder.UseSetting("Reciplex:SearchExporter:Enable", "false");
                    builder.ConfigureTestServices(services =>
                    {
                        services.AddDataProtection().UseEphemeralDataProtectionProvider();
                        services.PostConfigure<CookieAuthenticationOptions>(
                            CookieAuthenticationDefaults.AuthenticationScheme,
                            options => options.Cookie.SecurePolicy = CookieSecurePolicy.None
                        );
                        services.PostConfigure<JwtBearerOptions>(
                            JwtBearerDefaults.AuthenticationScheme,
                            options =>
                            {
                                OpenIdConnectConfiguration configuration = new()
                                {
                                    Issuer = Authority,
                                };
                                configuration.SigningKeys.Add(SigningKey);
                                options.ConfigurationManager =
                                    new StaticConfigurationManager<OpenIdConnectConfiguration>(
                                        configuration
                                    );
                            }
                        );
                        services.PostConfigure<AntiforgeryOptions>(options =>
                            options.Cookie.SecurePolicy = CookieSecurePolicy.None
                        );
                        services
                            .AddControllers()
                            .AddApplicationPart(typeof(TestAntiforgeryController).Assembly);
                        foreach (
                            ServiceDescriptor descriptor in services
                                .Where(d =>
                                    d.ServiceType == typeof(IHostedService)
                                    && d.ImplementationType?.Assembly
                                        == typeof(SearchExporterOptions).Assembly
                                )
                                .ToList()
                        )
                        {
                            services.Remove(descriptor);
                        }
                    });
                });
            HttpClient client = factory.CreateClient();
            return Task.FromResult(new TestHost(factory, client));
        }

        public async Task<string> GetXsrfTokenAsync()
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/xsrf");
            request.Headers.Add("X-Requested-With", "reciplex js");
            HttpResponseMessage response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            XsrfResponse? payload = await response.Content.ReadFromJsonAsync<XsrfResponse>(
                JsonSerializerOptions.Web
            );
            Assert.NotNull(payload);
            return payload.XsrfToken;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _factory.DisposeAsync();
        }
    }
}

[ApiController]
[Route("test")]
public sealed class TestAuthController : ControllerBase
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";

    [AllowAnonymous]
    [HttpGet("login")]
    public async Task<IActionResult> Login([FromQuery] string? scopes)
    {
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Iss, Authority),
            new(JwtRegisteredClaimNames.Sub, Subject),
        ];
        if (!string.IsNullOrWhiteSpace(scopes))
        {
            foreach (
                string scope in scopes.Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
            )
            {
                claims.Add(new Claim(Scopes.ClaimType, scope));
            }
        }

        ClaimsPrincipal principal = new(
            new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)
        );
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal
        );
        return Ok();
    }

    [Authorize]
    [HttpGet("protected")]
    public IActionResult Protected([FromQuery] string required)
    {
        string[] requiredScopes = required.Split(',', StringSplitOptions.RemoveEmptyEntries);
        RequestAccessResult result = HttpContext.RequestHasRequiredScopes(requiredScopes);
        return result == RequestAccessResult.Allowed ? Ok() : Forbid();
    }

    [HttpGet("api-scope")]
    public IActionResult ApiScope()
    {
        return Ok();
    }
}

[ApiController]
[Route("test")]
public sealed class TestAntiforgeryController : ControllerBase
{
    [HttpPost("antiforgery")]
    [Authorize]
    [ValidateAntiforgeryTokenUnlessJwt]
    public IActionResult PostAntiforgery()
    {
        return Ok();
    }
}
