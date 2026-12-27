using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authentication;
using Reciplex.Server.AccessControl.Options;

namespace Tests.Reciplex.Server.AccessControl.Authentication;

public sealed class AccessControlWebApplicationExtensionsTests
{
    [Fact]
    public void CreateBackchannelPrimaryHandler_WithoutOverride_DisablesAutoRedirect()
    {
        ReciplexOpenIdConnectOptions options = new()
        {
            Enable = true,
            Authority = "https://idp.example.com",
        };
        using ServiceProvider serviceProvider = CreateServiceProvider(options);

        HttpMessageHandler handler =
            AccessControlWebApplicationExtensions.CreateBackchannelPrimaryHandler(serviceProvider);

        HttpClientHandler httpClientHandler = Assert.IsType<HttpClientHandler>(handler);
        Assert.False(httpClientHandler.AllowAutoRedirect);
    }

    [Fact]
    public void CreateBackchannelPrimaryHandler_WithOverride_DisablesAutoRedirect()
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
            AccessControlWebApplicationExtensions.CreateBackchannelPrimaryHandler(serviceProvider);

        OidcOverrideBackChannelRoutingHandler routingHandler =
            Assert.IsType<OidcOverrideBackChannelRoutingHandler>(handler);
        HttpClientHandler httpClientHandler = Assert.IsType<HttpClientHandler>(
            routingHandler.InnerHandler
        );
        Assert.False(httpClientHandler.AllowAutoRedirect);
    }

    [Fact]
    public void AddOpenIdConnect_WithSharedBackchannelClient_UsesConfiguredClient()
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
    public void AddOpenIdConnect_WithOidcEnabled_RequestsBrowserScopes()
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
        Assert.Contains(Scopes.Api, options.Scope);
        Assert.DoesNotContain(Scopes.Mcp, options.Scope);
    }

    [Fact]
    public void AddOpenIdConnect_WithJwtEnabled_RequestsApiResource()
    {
        WebApplicationBuilder builder = CreateBuilder(enableJwt: true);
        builder.AddOpenIdConnect();
        using ServiceProvider services = builder.Services.BuildServiceProvider();
        OpenIdConnectOptions options = services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);

        Assert.Equal("https://reciplex.example.com/api/v1/mcp", options.Resource);
    }

    [Fact]
    public void AddOpenIdConnect_WithJwtEnabled_ConfiguresJwtBearerOptions()
    {
        WebApplicationBuilder builder = CreateBuilder(enableJwt: true);
        builder.AddOpenIdConnect();
        using ServiceProvider services = builder.Services.BuildServiceProvider();
        JwtBearerOptions options = services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.Equal("https://idp.example.com", options.Authority);
        Assert.False(options.RequireHttpsMetadata);
        Assert.Equal("https://reciplex.example.com/api/v1/mcp", options.Audience);
        Assert.False(options.MapInboundClaims);
        Assert.True(options.IncludeErrorDetails);
        Assert.False(options.SaveToken);
        Assert.True(options.TokenValidationParameters.ValidateIssuer);
        Assert.Equal("https://idp.example.com", options.TokenValidationParameters.ValidIssuer);
        Assert.True(options.TokenValidationParameters.ValidateAudience);
        Assert.Equal(
            "https://reciplex.example.com/api/v1/mcp",
            options.TokenValidationParameters.ValidAudience
        );
        Assert.True(options.TokenValidationParameters.ValidateLifetime);
        Assert.True(options.TokenValidationParameters.RequireExpirationTime);
        Assert.Equal(TimeSpan.FromSeconds(30), options.TokenValidationParameters.ClockSkew);
        Assert.True(options.TokenValidationParameters.RequireSignedTokens);
        Assert.True(options.TokenValidationParameters.ValidateIssuerSigningKey);
        Assert.Equal(
            ReciplexJwtOptions.DefaultAllowedAlgorithms,
            options.TokenValidationParameters.ValidAlgorithms
        );
        Assert.Equal(
            JwtBearerDefaults.AuthenticationScheme,
            options.TokenValidationParameters.AuthenticationType
        );
    }

    [Fact]
    public void AddOpenIdConnect_WithJwtEnabledAndSharedBackchannelClient_UsesConfiguredClient()
    {
        WebApplicationBuilder builder = CreateBuilder(enableJwt: true);
        builder.AddOpenIdConnect();
        builder
            .Services.AddHttpClient(AccessControlWebApplicationExtensions.BackchannelClientName)
            .ConfigureHttpClient(client =>
                client.DefaultRequestHeaders.Add("X-Jwt-Backchannel", "shared")
            );

        using ServiceProvider services = builder.Services.BuildServiceProvider();
        JwtBearerOptions options = services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.NotNull(options.Backchannel);
        Assert.True(options.Backchannel.DefaultRequestHeaders.Contains("X-Jwt-Backchannel"));
    }

    [Fact]
    public async Task AddOpenIdConnect_WithJwtEnabled_RegistersPolicyScheme()
    {
        WebApplicationBuilder builder = CreateBuilder(enableJwt: true);
        builder.AddOpenIdConnect();
        using ServiceProvider services = builder.Services.BuildServiceProvider();

        AuthenticationOptions options = services
            .GetRequiredService<IOptionsMonitor<AuthenticationOptions>>()
            .Get(Microsoft.Extensions.Options.Options.DefaultName);
        IAuthenticationSchemeProvider schemeProvider =
            services.GetRequiredService<IAuthenticationSchemeProvider>();

        Assert.Equal(AccessControlWebApplicationExtensions.PolicyScheme, options.DefaultScheme);
        Assert.Equal(
            AccessControlWebApplicationExtensions.PolicyScheme,
            options.DefaultChallengeScheme
        );
        Assert.Equal(
            AccessControlWebApplicationExtensions.PolicyScheme,
            options.DefaultForbidScheme
        );
        Assert.NotNull(await schemeProvider.GetSchemeAsync(JwtBearerDefaults.AuthenticationScheme));
        Assert.NotNull(
            await schemeProvider.GetSchemeAsync(AccessControlWebApplicationExtensions.PolicyScheme)
        );
    }

    [Fact]
    public async Task AddOpenIdConnect_WithJwtDisabled_RegistersAuthenticationSchemes()
    {
        WebApplicationBuilder builder = CreateBuilder();
        builder.AddOpenIdConnect();
        using ServiceProvider services = builder.Services.BuildServiceProvider();
        IAuthenticationSchemeProvider schemeProvider =
            services.GetRequiredService<IAuthenticationSchemeProvider>();

        Assert.NotNull(await schemeProvider.GetSchemeAsync(JwtBearerDefaults.AuthenticationScheme));
        Assert.NotNull(
            await schemeProvider.GetSchemeAsync(AccessControlWebApplicationExtensions.PolicyScheme)
        );
        Assert.NotNull(
            await schemeProvider.GetSchemeAsync(CookieAuthenticationDefaults.AuthenticationScheme)
        );
    }

    [Theory]
    [InlineData("Bearer token", true, JwtBearerDefaults.AuthenticationScheme)]
    [InlineData("bearer token", true, JwtBearerDefaults.AuthenticationScheme)]
    [InlineData("Bearer", true, JwtBearerDefaults.AuthenticationScheme)]
    [InlineData("Bearer    ", true, JwtBearerDefaults.AuthenticationScheme)]
    [InlineData("Basic dXNlcjpwYXNz", true, CookieAuthenticationDefaults.AuthenticationScheme)]
    [InlineData("BearerToken", true, CookieAuthenticationDefaults.AuthenticationScheme)]
    [InlineData("", true, CookieAuthenticationDefaults.AuthenticationScheme)]
    [InlineData("Bearer token", false, DefaultChallengeHandler.Schema)]
    [InlineData("bearer token", false, DefaultChallengeHandler.Schema)]
    [InlineData("Basic dXNlcjpwYXNz", false, CookieAuthenticationDefaults.AuthenticationScheme)]
    [InlineData("", false, CookieAuthenticationDefaults.AuthenticationScheme)]
    public void SelectAuthenticationScheme_WithHeaderAndJwtSetting_SelectsExpectedScheme(
        string authorization,
        bool jwtEnabled,
        string expectedScheme
    )
    {
        using ServiceProvider provider = CreateJwtOptionsServiceProvider(jwtEnabled);
        DefaultHttpContext context = new() { RequestServices = provider };
        if (!string.IsNullOrEmpty(authorization))
        {
            context.Request.Headers.Authorization = authorization;
        }

        string scheme = AccessControlWebApplicationExtensions.SelectAuthenticationScheme(context);

        Assert.Equal(expectedScheme, scheme);
    }

    [Fact]
    public void AddScopeClaims_SpaceDelimitedScopes_AddsDeduplicatedClaims()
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
    public void AddScopeClaims_WhitespaceScopes_AddsNoClaims()
    {
        ClaimsIdentity identity = new();
        ClaimsPrincipal principal = new(identity);

        AccessControlWebApplicationExtensions.AddScopeClaims(principal, "  ");

        Assert.Empty(identity.FindAll(Scopes.ClaimType));
    }

    [Fact]
    public void NormalizeScopeClaims_DelimitedDuplicateClaims_SplitsAndDeduplicatesClaims()
    {
        ClaimsIdentity identity = new([
            new Claim(Scopes.ClaimType, "books:read users:write"),
            new Claim(Scopes.ClaimType, "users:write books:write"),
        ]);
        ClaimsPrincipal principal = new(identity);

        AccessControlWebApplicationExtensions.NormalizeScopeClaims(principal);

        Assert.Equal(
            ["books:read", "users:write", "books:write"],
            identity.FindAll(Scopes.ClaimType).Select(claim => claim.Value)
        );
    }

    [Fact]
    public void NormalizeScopeClaims_NonScopeClaims_PreservesClaims()
    {
        ClaimsIdentity identity = new([
            new Claim(JwtRegisteredClaimNames.Iss, "https://idp.example.com"),
            new Claim(JwtRegisteredClaimNames.Sub, "subject"),
            new Claim(Scopes.ClaimType, "books:read books:write"),
        ]);
        ClaimsPrincipal principal = new(identity);

        AccessControlWebApplicationExtensions.NormalizeScopeClaims(principal);

        Assert.Equal(
            "https://idp.example.com",
            identity.FindFirst(JwtRegisteredClaimNames.Iss)?.Value
        );
        Assert.Equal("subject", identity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value);
        Assert.Equal(
            ["books:read", "books:write"],
            identity.FindAll(Scopes.ClaimType).Select(claim => claim.Value)
        );
    }

    [Fact]
    public async Task ValidateOnStart_UnsafeDowngradeWithoutOptIn_ThrowsOptionsValidationException()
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
    public async Task ValidateOnStart_DisabledWithInvalidOptions_Succeeds()
    {
        WebApplicationBuilder builder = CreateBuilder();
        builder.Configuration["Reciplex:Oidc:Enable"] = "false";
        builder.Configuration["Reciplex:Oidc:Authority"] = "not a uri";
        builder.Configuration["Reciplex:Oidc:BackChannelHostOverride"] =
            "http://pocketid:1411/prefix";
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

    private static ServiceProvider CreateJwtOptionsServiceProvider(bool jwtEnabled)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IOptions<ReciplexJwtOptions>>(
            Microsoft.Extensions.Options.Options.Create(
                new ReciplexJwtOptions { Enable = jwtEnabled }
            )
        );
        return services.BuildServiceProvider();
    }

    private static WebApplicationBuilder CreateBuilder(bool enableJwt = false)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        Dictionary<string, string?> configuration = new()
        {
            ["Reciplex:Oidc:Enable"] = "true",
            ["Reciplex:Oidc:Authority"] = "https://idp.example.com",
            ["Reciplex:Oidc:BackChannelHostOverride"] = "http://pocketid:1411",
            ["Reciplex:Oidc:InsecureDisableHttps"] = "true",
            ["Reciplex:OidcSecrets:ClientId"] = "client",
            ["Reciplex:OidcSecrets:ClientSecret"] = "secret",
        };

        configuration["Reciplex:Oidc:Audience"] = "https://reciplex.example.com/api/v1/mcp";
        if (enableJwt)
        {
            configuration["Reciplex:Jwt:Enable"] = "true";
        }

        builder.Configuration.AddInMemoryCollection(configuration);
        return builder;
    }
}
