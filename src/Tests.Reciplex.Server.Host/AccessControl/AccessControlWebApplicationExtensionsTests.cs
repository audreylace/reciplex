using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Reciplex.Server.Host.AccessControl;
using Reciplex.Server.Host.Options;

namespace Tests.Reciplex.Server.Host.AccessControl;

public sealed class AccessControlWebApplicationExtensionsTests
{
    [Fact]
    public void CreateBackchannelPrimaryHandler_DisablesAutoRedirect()
    {
        ReciplexOpenIdConnectOptions options = new()
        {
            Enable = true,
            Authority = "https://idp.example.com",
        };
        using ServiceProvider serviceProvider = CreateServiceProvider(options);

        HttpMessageHandler handler =
            AccessControlWebApplicationExtensions.CreateBackchannelPrimaryHandler(
                serviceProvider
            );

        HttpClientHandler httpClientHandler = Assert.IsType<HttpClientHandler>(handler);
        Assert.False(httpClientHandler.AllowAutoRedirect);
    }

    [Fact]
    public void CreateBackchannelPrimaryHandler_DisablesAutoRedirectWithOverride()
    {
        ReciplexOpenIdConnectOptions options = new()
        {
            Enable = true,
            Authority = "https://idp.example.com",
            BackChannelHostOverride = "http://pocketid:1411",
            InsecureDisableHttps = true,
        };
        using ServiceProvider serviceProvider = CreateServiceProvider(options);

        HttpMessageHandler handler =
            AccessControlWebApplicationExtensions.CreateBackchannelPrimaryHandler(
                serviceProvider
            );

        OidcOverrideBackChannelRoutingHandler routingHandler =
            Assert.IsType<OidcOverrideBackChannelRoutingHandler>(handler);
        HttpClientHandler httpClientHandler = Assert.IsType<HttpClientHandler>(
            routingHandler.InnerHandler
        );
        Assert.False(httpClientHandler.AllowAutoRedirect);
    }

    [Fact]
    public void AddOpenIdConnect_UsesSharedBackchannelClient()
    {
        WebApplicationBuilder builder = CreateBuilder();
        builder.AddOpenIdConnect();
        builder
            .Services.AddHttpClient(AccessControlWebApplicationExtensions.BackchannelClientName)
            .ConfigureHttpClient(client =>
                client.DefaultRequestHeaders.Add("X-Backchannel-Client", "shared")
            );

        using ServiceProvider services = builder.Services.BuildServiceProvider();
        OpenIdConnectOptions options = services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);

        Assert.NotNull(options.Backchannel);
        Assert.True(options.Backchannel.DefaultRequestHeaders.Contains("X-Backchannel-Client"));
    }

    [Fact]
    public void AddOpenIdConnect_RequestsBrowserScopes()
    {
        WebApplicationBuilder builder = CreateBuilder();
        builder.AddOpenIdConnect();
        using ServiceProvider services = builder.Services.BuildServiceProvider();
        OpenIdConnectOptions options = services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);

        Assert.Contains("openid", options.Scope);
        Assert.Contains("profile", options.Scope);
        Assert.Contains("email", options.Scope);
        foreach (string scope in Scopes.BrowserSession)
        {
            Assert.Contains(scope, options.Scope);
        }
    }

    [Fact]
    public void AddScopeClaims_MapsSpaceDelimitedScopesToClaims()
    {
        ClaimsIdentity identity = new();
        ClaimsPrincipal principal = new(identity);

        AccessControlWebApplicationExtensions.AddScopeClaims(
            principal,
            "books:read users:write books:read"
        );

        Assert.Equal(
            ["books:read", "users:write"],
            identity.FindAll(Scopes.ClaimType).Select(claim => claim.Value)
        );
    }

    [Fact]
    public void AddScopeClaims_IgnoresMissingScopes()
    {
        ClaimsIdentity identity = new();
        ClaimsPrincipal principal = new(identity);

        AccessControlWebApplicationExtensions.AddScopeClaims(principal, "  ");

        Assert.Empty(identity.FindAll(Scopes.ClaimType));
    }

    [Fact]
    public async Task ValidateOnStart_RejectsDowngradeAtStartup()
    {
        WebApplicationBuilder builder = CreateBuilder();
        builder.Configuration["Reciplex:Oidc:InsecureDisableHttps"] = "false";
        builder.AddOpenIdConnect();
        await using WebApplication app = builder.Build();
        IAsyncStartupValidator validator =
            app.Services.GetRequiredService<IAsyncStartupValidator>();

        await Assert.ThrowsAsync<OptionsValidationException>(() =>
            validator.ValidateAsync(CancellationToken.None)
        );
    }

    [Fact]
    public async Task ValidateOnStart_SkipsValidationWhenDisabled()
    {
        WebApplicationBuilder builder = CreateBuilder();
        builder.Configuration["Reciplex:Oidc:Enable"] = "false";
        builder.Configuration["Reciplex:Oidc:Authority"] = "not a uri";
        builder.Configuration["Reciplex:Oidc:BackChannelHostOverride"] = "http://pocketid:1411/prefix";
        builder.AddOpenIdConnect();
        await using WebApplication app = builder.Build();
        IAsyncStartupValidator validator =
            app.Services.GetRequiredService<IAsyncStartupValidator>();

        await validator.ValidateAsync(CancellationToken.None);
    }

    private static ServiceProvider CreateServiceProvider(ReciplexOpenIdConnectOptions options)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options));
        return services.BuildServiceProvider();
    }

    private static WebApplicationBuilder CreateBuilder()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Reciplex:Oidc:Enable"] = "true",
                ["Reciplex:Oidc:Authority"] = "https://idp.example.com",
                ["Reciplex:Oidc:BackChannelHostOverride"] = "http://pocketid:1411",
                ["Reciplex:Oidc:InsecureDisableHttps"] = "true",
                ["Reciplex:OidcSecrets:ClientId"] = "client",
                ["Reciplex:OidcSecrets:ClientSecret"] = "secret",
            }
        );
        return builder;
    }
}
