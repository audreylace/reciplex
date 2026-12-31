using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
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
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Antiforgery;
using Reciplex.Server.AccessControl.Authentication;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.AccessControl.Metadata;
using Reciplex.Server.AccessControl.Options;

namespace Tests.Reciplex.Server.AccessControl.Authentication;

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
        string token = CreateToken(spaceDelimitedScopes: "books:read users:read");

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/test/protected?required=books:read,users:read",
            token
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_RepeatedScopeClaims_AllowsRequest()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.BooksRead, Scopes.UsersRead]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/test/protected?required=books:read,users:read",
            token
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_JwtWithPartialScope_ReturnsForbiddenWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.BooksRead]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/test/protected?required=books:read,books:write",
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
        string token = CreateToken();

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/test/protected?required=books:read",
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
            "/test/api-scope",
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
            "/test/api-scope",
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

        HttpResponseMessage response = await host.Client.GetAsync("/test/api-scope");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_CookieWithoutApiScope_ReturnsForbiddenFromApiScopePolicy()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksRead);

        HttpResponseMessage response = await host.Client.GetAsync("/test/api-scope");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_CookieWithoutScopes_ReturnsForbidden()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client);

        HttpResponseMessage response = await host.Client.GetAsync(
            "/test/protected?required=books:read"
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_CookieWithRequiredScope_ReturnsOk()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksRead);

        HttpResponseMessage response = await host.Client.GetAsync(
            "/test/protected?required=books:read"
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_CookieWithPartialScope_ReturnsForbidden()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksRead);

        HttpResponseMessage response = await host.Client.GetAsync(
            "/test/protected?required=books:read,books:write"
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Authenticate_MissingCredentials_ReturnsCookieUnauthorized()
    {
        await using TestHost host = await TestHost.StartAsync();

        HttpResponseMessage response = await host.Client.GetAsync(
            "/test/protected?required=books:read"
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
            "/test/protected?required=books:read",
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
            "/test/protected?required=books:read"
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
            "/test/protected?required=books:read"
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
            $"{ProtectedResourceMetadataEndpoint.Path}/test/resource"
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
    public async Task Authenticate_BrowserIdToken_ReturnsUnauthorizedWithBearerChallenge()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(
            audience: "reciplex-browser",
            extraClaims: new Dictionary<string, object>
            {
                ["nonce"] = "nonce",
                ["auth_time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            }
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
            "/test/protected?required=books:read"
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
            "/test/protected?required=books:read",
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
        string token = CreateToken(scopes: [Scopes.BooksRead]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/test/protected?required=books:read,books:write",
            token
        );

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => string.Equals(header.Scheme, "Bearer", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Authenticate_NonBearerAuthorizationWithCookie_ReturnsOk()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksRead);
        using HttpRequestMessage request = new(
            HttpMethod.Get,
            "/test/protected?required=books:read"
        );
        request.Headers.TryAddWithoutValidation("Authorization", "Basic dXNlcjpwYXNz");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_JwtBearer_AllowsMutation()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.BooksWrite]);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Post,
            "/test/antiforgery",
            token
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_CookieWithoutToken_ReturnsBadRequest()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksWrite);

        HttpResponseMessage response = await host.Client.PostAsync("/test/antiforgery", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_CookieWithToken_AllowsMutation()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksWrite);
        string xsrfToken = await host.Client.GetStringAsync("/test/xsrf");
        using HttpRequestMessage request = new(HttpMethod.Post, "/test/antiforgery");
        request.Headers.Add("X-XSRF-TOKEN", xsrfToken);

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_InvalidBearerWithCookie_ReturnsUnauthorized()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksWrite);

        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Post,
            "/test/antiforgery",
            "not-a-jwt"
        );

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ValidateAntiforgeryTokenUnlessJwt_NonBearerAuthorizationWithCookie_ReturnsBadRequest()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksWrite);
        using HttpRequestMessage request = new(HttpMethod.Post, "/test/antiforgery");
        request.Headers.TryAddWithoutValidation("Authorization", "Basic dXNlcjpwYXNz");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task AssertRejectedAsync(TestHost host, string token)
    {
        HttpResponseMessage response = await SendAsync(
            host.Client,
            HttpMethod.Get,
            "/test/protected?required=books:read",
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
        HttpResponseMessage response = await client.GetAsync($"/test/login?scopes={query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static string CreateToken(
        string issuer = Authority,
        string audience = Audience,
        DateTime? expires = null,
        string[]? scopes = null,
        string? spaceDelimitedScopes = null,
        IDictionary<string, object>? extraClaims = null,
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

        if (extraClaims is not null)
        {
            foreach (KeyValuePair<string, object> claim in extraClaims)
            {
                payload[claim.Key] = claim.Value;
            }
        }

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
        private readonly WebApplication _app;

        private TestHost(WebApplication app, HttpClient client)
        {
            _app = app;
            Client = client;
        }

        public HttpClient Client { get; }

        public string CookieName =>
            _app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
                .Get(CookieAuthenticationDefaults.AuthenticationScheme)
                .Cookie.Name
            ?? $"{CookieAuthenticationDefaults.CookiePrefix}{CookieAuthenticationDefaults.AuthenticationScheme}";

        public static async Task<TestHost> StartAsync(bool jwtEnabled = true)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(
                new WebApplicationOptions { EnvironmentName = Environments.Development }
            );
            builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
            builder.Logging.ClearProviders();
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Reciplex:Oidc:Enable"] = "true",
                    ["Reciplex:Oidc:Authority"] = Authority,
                    ["Reciplex:Oidc:InsecureDisableHttps"] = "false",
                    ["Reciplex:OidcSecrets:ClientId"] = "reciplex-browser",
                    ["Reciplex:OidcSecrets:ClientSecret"] = "secret",
                    ["Reciplex:Jwt:Enable"] = jwtEnabled ? "true" : "false",
                    ["Reciplex:Oidc:Audience"] = Audience,
                    ["Reciplex:Routing:Domain"] = "https://reciplex.example.com",
                }
            );

            builder.Services.Configure<RoutingOptions>(
                builder.Configuration.GetSection(RoutingOptions.SectionPath)
            );
            builder.Services.AddAuthorization();
            builder.AddOpenIdConnect();
            builder.Services.PostConfigure<CookieAuthenticationOptions>(
                CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.Cookie.SecurePolicy = CookieSecurePolicy.None
            );
            builder.Services.PostConfigure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme,
                options =>
                {
                    OpenIdConnectConfiguration configuration = new() { Issuer = Authority };
                    configuration.SigningKeys.Add(SigningKey);
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                }
            );
            builder.Services.AddAntiforgery(options =>
            {
                options.HeaderName = "X-XSRF-TOKEN";
                options.Cookie.SecurePolicy = CookieSecurePolicy.None;
                options.Cookie.SameSite = SameSiteMode.Strict;
            });
            builder
                .Services.AddControllers()
                .AddApplicationPart(typeof(TestAntiforgeryController).Assembly);

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapProtectedResourceMetadata("/test/resource");
            app.MapGet(
                "/test/login",
                async (HttpContext context, string? scopes) =>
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
                                StringSplitOptions.RemoveEmptyEntries
                                    | StringSplitOptions.TrimEntries
                            )
                        )
                        {
                            claims.Add(new Claim(Scopes.ClaimType, scope));
                        }
                    }

                    ClaimsPrincipal principal = new(
                        new ClaimsIdentity(
                            claims,
                            CookieAuthenticationDefaults.AuthenticationScheme
                        )
                    );
                    await context.SignInAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        principal
                    );
                    return Results.Ok();
                }
            );
            app.MapGet(
                "/test/xsrf",
                (HttpContext context) =>
                {
                    IAntiforgery antiforgery =
                        context.RequestServices.GetRequiredService<IAntiforgery>();
                    string token = antiforgery.GetAndStoreTokens(context).RequestToken ?? "";
                    return Results.Text(token);
                }
            );
            app.MapGet("/test/api-scope", () => Results.Ok())
                .RequireAuthorization(policy =>
                {
                    policy.RequireAuthenticatedUser();
                    policy.AddRequirements(new ScopeRequirement(Scopes.Api));
                });
            app.MapGet(
                    "/test/protected",
                    (HttpContext context, string required) =>
                    {
                        string[] requiredScopes = required.Split(
                            ',',
                            StringSplitOptions.RemoveEmptyEntries
                        );
                        RequestAccessResult result = context.RequestHasRequiredScopes(
                            requiredScopes
                        );
                        return result == RequestAccessResult.Allowed
                            ? Results.Ok()
                            : Results.Forbid();
                    }
                )
                .RequireAuthorization();
            app.MapControllers();
            app.Urls.Add("http://127.0.0.1:0");

            await app.StartAsync();

            IServer server = app.Services.GetRequiredService<IServer>();
            string address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
            HttpClientHandler handler = new()
            {
                CookieContainer = new CookieContainer(),
                UseCookies = true,
            };
            HttpClient client = new(handler) { BaseAddress = new Uri(address) };
            return new TestHost(app, client);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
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
