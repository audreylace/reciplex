using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authentication;
using Reciplex.Server.AccessControl.Options;
using Reciplex.Server.Host.Controllers;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class XsrfControllerTests
{
    private const string Authority = "https://idp.example.com";
    private const string Audience = "https://reciplex.example.com/api/v1/mcp";
    private const string Subject = "subject";

    private static readonly RsaSecurityKey SigningKey = CreateSigningKey();

    [Fact]
    public async Task PostGetXsrfToken_JwtBearerSession_ReturnsUnauthorized()
    {
        await using TestHost host = await TestHost.StartAsync();
        string token = CreateToken(scopes: [Scopes.BooksWrite]);
        using HttpRequestMessage request = new(HttpMethod.Post, "/xsrf");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("X-Requested-With", "reciplex js");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostGetXsrfToken_CookieSession_ReturnsOk()
    {
        await using TestHost host = await TestHost.StartAsync();
        await SignInCookieAsync(host.Client, Scopes.BooksWrite);
        using HttpRequestMessage request = new(HttpMethod.Post, "/xsrf");
        request.Headers.Add("X-Requested-With", "reciplex js");

        HttpResponseMessage response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task SignInCookieAsync(HttpClient client, params string[] scopes)
    {
        string query = Uri.EscapeDataString(string.Join(',', scopes));
        HttpResponseMessage response = await client.GetAsync($"/test/login?scopes={query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static string CreateToken(string[] scopes)
    {
        List<Claim> claims = [new(JwtRegisteredClaimNames.Sub, Subject)];
        claims.AddRange(scopes.Select(scope => new Claim(Scopes.ClaimType, scope)));
        JwtPayload payload = new(
            Authority,
            Audience,
            claims,
            notBefore: null,
            expires: DateTime.UtcNow.AddMinutes(5)
        );
        SigningCredentials credentials = new(SigningKey, SecurityAlgorithms.RsaSha256);
        return new JwtSecurityTokenHandler().WriteToken(
            new JwtSecurityToken(new JwtHeader(credentials), payload)
        );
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

        public static async Task<TestHost> StartAsync()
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
                    ["Reciplex:Jwt:Enable"] = "true",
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
            builder.Services.AddControllers().AddApplicationPart(typeof(XsrfController).Assembly);

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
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
