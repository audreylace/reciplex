using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Reciplex.Server.Host.Metrics;
using Reciplex.Server.Host.Options;

namespace Reciplex.Server.Host.AccessControl;

/// <summary>
/// <see cref="WebApplication"/> extensions for configuring authentication and authorization services in the pipeline
/// </summary>
public static class AccessControlWebApplicationExtensions
{
    /// <summary>
    /// The named back channel client for identity provider metadata and token requests
    /// </summary>
    internal const string BackchannelClientName = "IdentityProviderBackchannel";

    /// <summary>
    /// Adds and Configures OIDC for the application
    /// </summary>
    /// <param name="applicationBuilder">the app to configure</param>
    /// <returns><paramref name="applicationBuilder"/> with OIDC services added and configured</returns>
    public static WebApplicationBuilder AddOpenIdConnect(
        this WebApplicationBuilder applicationBuilder
    )
    {
        IConfigurationSection oidcSection = applicationBuilder.Configuration.GetSection(
            ReciplexOpenIdConnectOptions.SectionPath
        );
        applicationBuilder.Services.AddSingleton<
            IValidateOptions<ReciplexOpenIdConnectOptions>,
            ReciplexOpenIdConnectOptionsValidator
        >();
        applicationBuilder
            .Services.AddOptions<ReciplexOpenIdConnectOptions>()
            .Bind(oidcSection)
            .ValidateOnStart();

        if (!oidcSection.GetValue<bool>(nameof(ReciplexOpenIdConnectOptions.Enable)))
        {
            return applicationBuilder;
        }

        applicationBuilder.Services.Configure<ReciplexOpenIdConnectSecretsOptions>(
            applicationBuilder.Configuration.GetSection(
                ReciplexOpenIdConnectSecretsOptions.SectionPath
            )
        );

        AddBackchannelHttpClient(applicationBuilder);

        // add OIDC
        applicationBuilder
            .Services.AddAuthentication(options =>
            {
                // stores auth data in cookie
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;

                // default schema maps to 401
                options.DefaultChallengeScheme = DefaultChallengeHandler.Schema;
            })
            .AddScheme<AuthenticationSchemeOptions, DefaultChallengeHandler>(
                DefaultChallengeHandler.Schema,
                null
            )
            .AddCookie(o =>
            {
                // 401/403 for redirects as this is an API server
                o.Events.OnRedirectToLogin = (context) =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };

                o.Events.OnRedirectToAccessDenied = (context) =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };

                o.Cookie.HttpOnly = true;
                o.Cookie.IsEssential = true;
                o.Cookie.SameSite = SameSiteMode.Strict; // guard against some types of CSRF attacks
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always; // cookie over https only

                o.SlidingExpiration = true;
                o.ExpireTimeSpan = TimeSpan.FromDays(14);
            })
            .AddOpenIdConnect();

        ConfigureOpenIdConnectOptions(applicationBuilder);

        return applicationBuilder;
    }

    /// <summary>
    /// Adds the named back channel HTTP client shared by identity provider authentication schemes
    /// </summary>
    /// <param name="applicationBuilder">the app to configure</param>
    internal static void AddBackchannelHttpClient(WebApplicationBuilder applicationBuilder)
    {
        applicationBuilder
            .Services.AddHttpClient(BackchannelClientName)
            .ConfigurePrimaryHttpMessageHandler(CreateBackchannelPrimaryHandler)
            .ConfigureAdditionalHttpMessageHandlers(
                (handlers, serviceProvider) =>
                {
                    handlers.Add(new HttpMetricsClientEnricherHandler("OpenIdConnect"));
                }
            );
    }

    /// <summary>
    /// Creates the primary HTTP handler used by the identity provider backchannel client
    /// </summary>
    /// <param name="serviceProvider">the service provider used to resolve validated options</param>
    /// <returns>the primary HTTP handler</returns>
    internal static HttpMessageHandler CreateBackchannelPrimaryHandler(
        IServiceProvider serviceProvider
    )
    {
        ReciplexOpenIdConnectOptions options = serviceProvider
            .GetRequiredService<IOptions<ReciplexOpenIdConnectOptions>>()
            .Value;
        var handler = new HttpClientHandler { AllowAutoRedirect = false };

        if (options.InsecureAcceptAnyServerCertificate)
        {
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        if (string.IsNullOrWhiteSpace(options.BackChannelHostOverride))
        {
            return handler;
        }

        return new OidcOverrideBackChannelRoutingHandler(
            new Uri(options.Authority, UriKind.Absolute),
            new Uri(options.BackChannelHostOverride, UriKind.Absolute),
            handler
        );
    }

    /// <summary>
    /// Configures <see cref="OpenIdConnectOptions" />
    /// </summary>
    /// <param name="applicationBuilder">the app builder</param>
    private static void ConfigureOpenIdConnectOptions(WebApplicationBuilder applicationBuilder)
    {
        applicationBuilder
            .Services.AddOptions<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme)
            .Configure<
                IHttpClientFactory,
                IOptions<ReciplexOpenIdConnectOptions>,
                IOptions<ReciplexOpenIdConnectSecretsOptions>
            >(
                (options, httpFactory, rOptions, rSecrets) =>
                {
                    ReciplexOpenIdConnectOptions connectOptions = rOptions.Value;
                    ReciplexOpenIdConnectSecretsOptions secretsOptions = rSecrets.Value;

                    options.Authority = connectOptions.Authority;
                    options.ClientId = secretsOptions.ClientId;
                    options.ClientSecret = secretsOptions.ClientSecret;

                    options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    options.ResponseType = OpenIdConnectResponseType.Code;

                    options.Scope.Clear();
                    options.Scope.Add("openid");
                    options.Scope.Add("profile");
                    options.Scope.Add("email");
                    foreach (string scope in Scopes.BrowserSession)
                    {
                        options.Scope.Add(scope);
                    }

                    options.ClaimActions.Remove("iss"); // keep iss
                    options.GetClaimsFromUserInfoEndpoint = true;
                    options.MapInboundClaims = false; // don't mutate our claims
                    options.SignedOutCallbackPath = "/api/v1/oidc/sign-out";
                    options.CallbackPath = "/api/v1/oidc/sign-in";
                    options.RequireHttpsMetadata = !connectOptions.InsecureDisableHttps;
                    options.TokenValidationParameters.NameClaimType = JwtRegisteredClaimNames.Name;

                    // OIDC is just to identify and authenticate user, after that,
                    // this application takes control of the session lifetime.
                    options.UseTokenLifetime = false;
                    options.SaveTokens = false;

                    options.Backchannel = httpFactory.CreateClient(BackchannelClientName);
                    options.Events.OnTicketReceived = context =>
                    {
                        context.Properties ??= new();
                        context.Properties.IsPersistent = true;
                        context.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14);

                        return Task.CompletedTask;
                    };

                    options.Events.OnTokenValidated = (
                        context =>
                        {
                            AddScopeClaims(context.Principal, context.TokenEndpointResponse?.Scope);

                            return Task.CompletedTask;
                        }
                    );
                }
            );
    }

    /// <summary>
    /// Adds granted scopes from the token response as scope claims on the principal
    /// </summary>
    /// <param name="principal">the principal receiving the claims</param>
    /// <param name="grantedScopes">the space-delimited scopes granted in the token response</param>
    internal static void AddScopeClaims(ClaimsPrincipal? principal, string? grantedScopes)
    {
        if (
            principal?.Identity is not ClaimsIdentity identity
            || string.IsNullOrWhiteSpace(grantedScopes)
        )
        {
            return;
        }

        foreach (
            string scope in grantedScopes.Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            if (!identity.HasClaim(Scopes.ClaimType, scope))
            {
                identity.AddClaim(new Claim(Scopes.ClaimType, scope));
            }
        }
    }
}
