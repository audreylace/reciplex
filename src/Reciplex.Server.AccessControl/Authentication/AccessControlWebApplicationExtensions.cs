using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Reciplex.Server.Abstractions.Metrics;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.AccessControl.Metadata;
using Reciplex.Server.AccessControl.Options;

namespace Reciplex.Server.AccessControl.Authentication;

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
    /// The policy scheme that selects cookie or JWT bearer authentication
    /// </summary>
    internal const string PolicyScheme = "ReciplexPolicy";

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
        IConfigurationSection jwtSection = applicationBuilder.Configuration.GetSection(
            ReciplexJwtOptions.SectionPath
        );
        applicationBuilder.Services.AddSingleton<
            IValidateOptions<ReciplexOpenIdConnectOptions>,
            ReciplexOpenIdConnectOptionsValidator
        >();
        applicationBuilder
            .Services.AddOptions<ReciplexOpenIdConnectOptions>()
            .Bind(oidcSection)
            .ValidateOnStart();
        applicationBuilder.Services.AddSingleton<
            IValidateOptions<ReciplexJwtOptions>,
            ReciplexJwtOptionsValidator
        >();
        applicationBuilder
            .Services.AddOptions<ReciplexJwtOptions>()
            .Bind(jwtSection)
            .ValidateOnStart();
        applicationBuilder.Services.AddHttpContextAccessor();
        applicationBuilder.Services.AddSingleton<
            IAuthorizationHandler,
            ScopeAuthorizationHandler
        >();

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
        AuthenticationBuilder authenticationBuilder = applicationBuilder
            .Services.AddAuthentication(options =>
            {
                options.DefaultScheme = PolicyScheme;
                options.DefaultChallengeScheme = PolicyScheme;
                options.DefaultForbidScheme = PolicyScheme;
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

        authenticationBuilder.AddPolicyScheme(
            PolicyScheme,
            PolicyScheme,
            options =>
            {
                options.ForwardDefaultSelector = SelectAuthenticationScheme;
            }
        );
        authenticationBuilder.AddJwtBearer();
        ConfigureJwtBearerOptions(applicationBuilder);

        ConfigureOpenIdConnectOptions(applicationBuilder);

        return applicationBuilder;
    }

    /// <summary>
    /// Selects JWT bearer authentication for bearer requests and cookie authentication otherwise
    /// </summary>
    /// <param name="context">the request context</param>
    /// <returns>the authentication scheme name</returns>
    internal static string SelectAuthenticationScheme(HttpContext context)
    {
        if (!HasBearerAuthorizationHeader(context.Request))
        {
            return CookieAuthenticationDefaults.AuthenticationScheme;
        }

        bool jwtEnabled = context
            .RequestServices.GetRequiredService<IOptions<ReciplexJwtOptions>>()
            .Value.Enable;
        return jwtEnabled ? JwtBearerDefaults.AuthenticationScheme : DefaultChallengeHandler.Schema;
    }

    private static bool HasBearerAuthorizationHeader(HttpRequest request)
    {
        string authorization = request.Headers.Authorization.ToString().TrimStart();
        return authorization.StartsWith("Bearer", StringComparison.OrdinalIgnoreCase)
            && (authorization.Length == 6 || char.IsWhiteSpace(authorization[6]));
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
    /// Configures <see cref="JwtBearerOptions" />
    /// </summary>
    /// <param name="applicationBuilder">the app builder</param>
    private static void ConfigureJwtBearerOptions(WebApplicationBuilder applicationBuilder)
    {
        applicationBuilder
            .Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<
                IHttpClientFactory,
                IOptions<ReciplexOpenIdConnectOptions>,
                IOptions<ReciplexJwtOptions>,
                IOptions<RoutingOptions>
            >(
                (options, httpFactory, rOidcOptions, rJwtOptions, routingOptions) =>
                {
                    ReciplexOpenIdConnectOptions connectOptions = rOidcOptions.Value;
                    ReciplexJwtOptions jwtOptions = rJwtOptions.Value;
                    string? resourceMetadataUrl =
                        ProtectedResourceMetadataEndpoint.BuildMetadataUrl(
                            routingOptions.Value.Domain
                        );

                    options.Authority = connectOptions.Authority;
                    options.RequireHttpsMetadata = !connectOptions.InsecureDisableHttps;
                    options.Audience = connectOptions.Audience;
                    options.MapInboundClaims = false;
                    options.IncludeErrorDetails = true;
                    options.SaveToken = false;
                    options.Backchannel = httpFactory.CreateClient(BackchannelClientName);
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = connectOptions.Authority,
                        ValidateAudience = true,
                        ValidAudience = connectOptions.Audience,
                        ValidateLifetime = true,
                        RequireExpirationTime = true,
                        ClockSkew = TimeSpan.FromSeconds(jwtOptions.ClockSkewSeconds),
                        RequireSignedTokens = true,
                        ValidateIssuerSigningKey = true,
                        ValidAlgorithms = jwtOptions.AllowedAlgorithms,
                        NameClaimType = JwtRegisteredClaimNames.Name,
                        AuthenticationType = JwtBearerDefaults.AuthenticationScheme,
                    };
                    options.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = context =>
                        {
                            NormalizeScopeClaims(context.Principal);

                            return Task.CompletedTask;
                        },
                        OnChallenge = context =>
                        {
                            if (resourceMetadataUrl is not null)
                            {
                                context.Response.OnStarting(() =>
                                {
                                    AppendResourceMetadata(context.Response, resourceMetadataUrl);
                                    return Task.CompletedTask;
                                });
                            }

                            return Task.CompletedTask;
                        },
                        OnForbidden = context =>
                        {
                            List<string> parameters = ["error=\"insufficient_scope\""];
                            string[]? requiredScopes =
                                context.HttpContext.RequiredScopesForChallenge();
                            if (requiredScopes is { Length: > 0 })
                            {
                                parameters.Add($"scope=\"{string.Join(' ', requiredScopes)}\"");
                            }
                            if (resourceMetadataUrl is not null)
                            {
                                parameters.Add($"resource_metadata=\"{resourceMetadataUrl}\"");
                            }

                            context.Response.Headers.WWWAuthenticate =
                                $"Bearer {string.Join(", ", parameters)}";
                            return Task.CompletedTask;
                        },
                    };
                }
            );
    }

    private static void AppendResourceMetadata(HttpResponse response, string resourceMetadataUrl)
    {
        string existing = response.Headers.WWWAuthenticate.ToString();
        if (string.IsNullOrWhiteSpace(existing))
        {
            response.Headers.WWWAuthenticate =
                $"Bearer resource_metadata=\"{resourceMetadataUrl}\"";
            return;
        }

        if (!existing.Contains("resource_metadata=", StringComparison.Ordinal))
        {
            string separator = string.Equals(
                existing.Trim(),
                "Bearer",
                StringComparison.OrdinalIgnoreCase
            )
                ? " "
                : ", ";
            response.Headers.WWWAuthenticate =
                $"{existing}{separator}resource_metadata=\"{resourceMetadataUrl}\"";
        }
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
                    options.Resource = connectOptions.Audience;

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
        if (principal?.Identity is not ClaimsIdentity identity)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(grantedScopes))
        {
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

        NormalizeScopeClaims(principal);
    }

    /// <summary>
    /// Replaces space-delimited or repeated scope claims with one claim per distinct scope
    /// </summary>
    /// <param name="principal">the principal whose scope claims are normalized</param>
    internal static void NormalizeScopeClaims(ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not ClaimsIdentity identity)
        {
            return;
        }

        List<Claim> existingClaims = [.. identity.FindAll(Scopes.ClaimType)];
        if (existingClaims.Count == 0)
        {
            return;
        }

        List<string> scopes =
        [
            .. existingClaims
                .SelectMany(claim =>
                    claim.Value.Split(
                        ' ',
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                    )
                )
                .Distinct(StringComparer.Ordinal),
        ];

        foreach (Claim claim in existingClaims)
        {
            identity.RemoveClaim(claim);
        }

        foreach (string scope in scopes)
        {
            identity.AddClaim(new Claim(Scopes.ClaimType, scope));
        }
    }
}
