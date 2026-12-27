using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using FakeItEasy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Server;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Options;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.SearchExporter;

namespace Tests.Reciplex.Server.Mcp;

internal sealed class McpTestMarkerService
{
    public string Value { get; } = "marker-service";
}

internal sealed class McpTestClient : IAsyncDisposable
{
    private readonly HttpClient _httpClient;

    private McpTestClient(McpClient client, HttpClient httpClient)
    {
        Client = client;
        _httpClient = httpClient;
    }

    public McpClient Client { get; }

    public static async Task<McpTestClient> CreateAsync(
        Uri baseAddress,
        string? subject = null,
        Action<HttpClient>? configureClient = null
    )
    {
        HttpClient httpClient = new() { BaseAddress = baseAddress };
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            "test-token"
        );
        if (subject is not null)
        {
            httpClient.DefaultRequestHeaders.Add("X-Test-Subject", subject);
        }
        configureClient?.Invoke(httpClient);

        HttpClientTransport transport = new(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(baseAddress, McpEndpointExtensions.Path),
                TransportMode = HttpTransportMode.StreamableHttp,
                EnableStandaloneGetStream = false,
            },
            httpClient
        );
        McpClient client = await McpClient.CreateAsync(transport);
        return new McpTestClient(client, httpClient);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        _httpClient.Dispose();
    }
}

internal sealed class McpTestHost : IAsyncDisposable
{
    private const string CookieAuthenticationScheme = "Cookies";
    private const string PolicyScheme = "ReciplexPolicy";
    private readonly WebApplication _app;

    private McpTestHost(WebApplication app, HttpClient client)
    {
        _app = app;
        Client = client;
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _app.Services;

    public IUsersService UsersService => Services.GetRequiredService<IUsersService>();

    public Uri BaseAddress => Client.BaseAddress!;

    public static async Task<McpTestHost> StartAsync(
        string[]? scopes = null,
        string subject = "test-subject",
        Action<IMcpServerBuilder>? configureMcp = null,
        IUsersService? usersService = null,
        IStringIdProvider? stringIdProvider = null,
        IRecipeBooksService? recipeBooksService = null,
        bool trustForwardedHeaders = false,
        IRecipesService? recipesService = null,
        ISearchIndexFacade? searchIndexFacade = null,
        bool includeMcpScope = true,
        bool enableJwt = true,
        bool registerJwtBearerScheme = true,
        bool useRealJwtBearer = false,
        Action<JwtBearerOptions>? configureJwtBearer = null
    )
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = Environments.Development }
        );
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Logging.ClearProviders();
        builder.Services.Configure<ReciplexJwtOptions>(options => options.Enable = enableJwt);
        builder.Services.AddSingleton<McpTestMarkerService>();
        IUsersService effectiveUsersService = usersService ?? A.Fake<IUsersService>();
        if (usersService is null)
        {
            A.CallTo(() =>
                    effectiveUsersService.GetUsersBySubjectAsync(
                        A<string>._,
                        A<string>._,
                        A<CancellationToken>._
                    )
                )
                .Returns(Task.FromResult(new List<UserDao>()));
        }
        builder.Services.AddSingleton(effectiveUsersService);
        builder.Services.AddSingleton(stringIdProvider ?? new TestStringIdProvider());
        builder.Services.AddSingleton(recipeBooksService ?? A.Fake<IRecipeBooksService>());
        builder.Services.AddSingleton(recipesService ?? A.Fake<IRecipesService>());
        builder.Services.AddSingleton(searchIndexFacade ?? A.Fake<ISearchIndexFacade>());
        string[] bearerScopes = includeMcpScope
            ? [.. new[] { Scopes.Mcp }.Concat(scopes ?? []).Distinct(StringComparer.Ordinal)]
            : scopes ?? [];
        AuthenticationBuilder authenticationBuilder = builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = PolicyScheme;
            options.DefaultChallengeScheme = PolicyScheme;
            options.DefaultForbidScheme = PolicyScheme;
        });
        if (registerJwtBearerScheme)
        {
            if (useRealJwtBearer)
            {
                authenticationBuilder.AddJwtBearer(options =>
                {
                    configureJwtBearer?.Invoke(options);
                });
            }
            else
            {
                authenticationBuilder.AddScheme<
                    TestAuthenticationOptions,
                    TestAuthenticationHandler
                >(
                    JwtBearerDefaults.AuthenticationScheme,
                    options =>
                    {
                        options.AuthenticationSource = TestAuthenticationSource.Bearer;
                        options.Scopes = bearerScopes;
                        options.Subject = subject;
                    }
                );
            }
        }
        authenticationBuilder
            .AddScheme<TestAuthenticationOptions, TestAuthenticationHandler>(
                CookieAuthenticationScheme,
                options =>
                {
                    options.AuthenticationSource = TestAuthenticationSource.Cookie;
                    options.Scopes = scopes ?? [];
                    options.Subject = subject;
                }
            )
            .AddPolicyScheme(
                PolicyScheme,
                PolicyScheme,
                options =>
                {
                    options.ForwardDefaultSelector = context =>
                        registerJwtBearerScheme
                        && context.Request.Headers.ContainsKey("Authorization")
                            ? JwtBearerDefaults.AuthenticationScheme
                            : CookieAuthenticationScheme;
                }
            );
        IMcpServerBuilder mcp = builder.Services.AddReciplexMcp();
        configureMcp?.Invoke(mcp);

        WebApplication app = builder.Build();
        try
        {
            if (trustForwardedHeaders)
            {
                ForwardedHeadersOptions forwardedHeadersOptions = new()
                {
                    ForwardedHeaders =
                        ForwardedHeaders.XForwardedFor
                        | ForwardedHeaders.XForwardedProto
                        | ForwardedHeaders.XForwardedHost,
                };
                forwardedHeadersOptions.KnownIPNetworks.Clear();
                forwardedHeadersOptions.KnownProxies.Clear();
                app.UseForwardedHeaders(forwardedHeadersOptions);
            }

            app.UseAuthentication();
            app.UseAuthorization();
            app.MapReciplexMcp();
            app.Urls.Add("http://127.0.0.1:0");

            await app.StartAsync();

            IServer server = app.Services.GetRequiredService<IServer>();
            string address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
            HttpClient client = new() { BaseAddress = new Uri(address) };
            return new McpTestHost(app, client);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    public Task<McpTestClient> ConnectAsync(
        string? subject = null,
        Action<HttpClient>? configureClient = null
    ) => McpTestClient.CreateAsync(BaseAddress, subject, configureClient);

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private enum TestAuthenticationSource
    {
        Bearer,
        Cookie,
    }

    private sealed class TestAuthenticationOptions : AuthenticationSchemeOptions
    {
        public TestAuthenticationSource AuthenticationSource { get; set; }

        public string[] Scopes { get; set; } = [];

        public string Subject { get; set; } = "test-subject";
    }

    private sealed class TestAuthenticationHandler(
        IOptionsMonitor<TestAuthenticationOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder
    ) : AuthenticationHandler<TestAuthenticationOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            bool hasCredentials = Options.AuthenticationSource switch
            {
                TestAuthenticationSource.Bearer => Request
                    .Headers.Authorization.ToString()
                    .StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase),
                TestAuthenticationSource.Cookie => Request
                    .Headers.Cookie.ToString()
                    .Contains("test-session=", StringComparison.Ordinal),
                _ => false,
            };
            if (!hasCredentials)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            string subject =
                Request.Headers.TryGetValue("X-Test-Subject", out var subjectHeader)
                && subjectHeader.Count > 0
                && !string.IsNullOrWhiteSpace(subjectHeader[0])
                    ? subjectHeader[0]!
                    : Options.Subject;
            List<Claim> claims =
            [
                new(JwtRegisteredClaimNames.Iss, "https://issuer.test"),
                new(JwtRegisteredClaimNames.Sub, subject),
            ];
            claims.AddRange(Options.Scopes.Select(scope => new Claim(Scopes.ClaimType, scope)));
            ClaimsIdentity identity = new(claims, Scheme.Name);
            AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}

internal sealed class TestStringIdProvider : IStringIdProvider
{
    public string AsString(long id) => $"key-{id}";

    public long? AsLong(string id) =>
        id.StartsWith("key-", StringComparison.Ordinal)
        && long.TryParse(id["key-".Length..], out long value)
            ? value
            : null;
}
