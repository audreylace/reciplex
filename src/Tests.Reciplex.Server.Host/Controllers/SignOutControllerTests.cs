using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.Host.Controllers;
using Reciplex.Server.Host.Models;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class SignOutControllerTests
{
    private const string Authority = "https://idp.example.com";
    private const string Subject = "subject";

    [Fact]
    public async Task PostSignOut_NoSession_ClearsCookie()
    {
        await using TestHost host = await TestHost.StartAsync();

        HttpResponseMessage response = await host.PostSignOutAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertCookieCleared(response);
    }

    [Fact]
    public async Task PostSignOut_CookieWithoutScopes_ClearsCookie()
    {
        await using TestHost host = await TestHost.StartAsync();
        await host.SignInAsync();

        HttpResponseMessage response = await host.PostSignOutAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertCookieCleared(response);
    }

    [Fact]
    public async Task PostGetXsrfToken_CookieWithoutScopes_ReturnsOk()
    {
        await using TestHost host = await TestHost.StartAsync();
        await host.SignInAsync();

        string token = await host.GetXsrfTokenAsync();

        Assert.False(string.IsNullOrWhiteSpace(token));
    }

    private static void AssertCookieCleared(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        Assert.Contains(
            cookies,
            cookie =>
                cookie.StartsWith(
                    $"{CookieAuthenticationDefaults.CookiePrefix}{CookieAuthenticationDefaults.AuthenticationScheme}=",
                    StringComparison.Ordinal
                )
        );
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
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddSingleton<IAuthorizationHandler, ScopeAuthorizationHandler>();
            builder.Services.AddAuthorization(options =>
            {
                options.AddPolicy(
                    "ReciplexApiScope",
                    policy => policy.AddRequirements(new ScopeRequirement(Scopes.Api))
                );
            });
            builder.Services.AddAuthentication().AddCookie();
            builder.Services.PostConfigure<CookieAuthenticationOptions>(
                CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.Cookie.SecurePolicy = CookieSecurePolicy.None
            );
            builder.Services.AddAntiforgery(options =>
            {
                options.HeaderName = "X-XSRF-TOKEN";
                options.Cookie.SecurePolicy = CookieSecurePolicy.None;
                options.Cookie.SameSite = SameSiteMode.Strict;
            });
            builder
                .Services.AddControllersWithViews()
                .AddApplicationPart(typeof(SignOutController).Assembly);

            WebApplication app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapGet(
                "/test/login",
                async (HttpContext context) =>
                {
                    ClaimsPrincipal principal = new(
                        new ClaimsIdentity(
                            [
                                new(JwtRegisteredClaimNames.Iss, Authority),
                                new(JwtRegisteredClaimNames.Sub, Subject),
                            ],
                            CookieAuthenticationDefaults.AuthenticationScheme
                        )
                    );
                    await context.SignInAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        principal
                    );
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                }
            );
            app.MapGroup("/api/v1").MapControllers().RequireAuthorization("ReciplexApiScope");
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

        public async Task SignInAsync()
        {
            HttpResponseMessage response = await Client.GetAsync("/test/login");
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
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

        public async Task<HttpResponseMessage> PostSignOutAsync()
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/sign-out");
            request.Headers.Add("X-XSRF-TOKEN", await GetXsrfTokenAsync());
            return await Client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
