using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Options;
using NodaTime;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Abstractions.Metrics;
using Reciplex.Server.Abstractions.StringIdProvider;
using Reciplex.Server.AccessControl;
using Reciplex.Server.AccessControl.Authentication;
using Reciplex.Server.AccessControl.Authorization;
using Reciplex.Server.AccessControl.Metadata;
using Reciplex.Server.AccessControl.Options;
using Reciplex.Server.Database;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.Host.Options;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Options;
using Reciplex.Server.Meilisearch;
using Reciplex.Server.SearchExporter;
using Reciplex.Server.SearchExporter.Options;
using Sqids;
using DataProtectionOptions = Reciplex.Server.Host.Options.DataProtectionOptions;

namespace Reciplex.Server.Host;

public class Program
{
    private const string ApiScopePolicy = "ReciplexApiScope";

    /// <summary>
    /// Test environment string
    /// </summary>
    internal const string TestingEnvironment = "Testing";

    /// <summary>
    /// Enables the testing environment and bypasses custom command line argument parsing
    /// </summary>
    /// <param name="builder">the web host builder</param>
    internal static void EnableTesting(IWebHostBuilder builder)
    {
        builder.UseEnvironment(TestingEnvironment);
        builder.UseSetting("noArgs", "");
    }

    /// <summary>
    /// Main entry point for application
    /// </summary>
    /// <param name="args"></param>
    /// <returns></returns>
    private static async Task Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        if (builder.Environment.IsEnvironment(TestingEnvironment))
        {
            foreach (
                JsonConfigurationSource source in builder
                    .Configuration.Sources.OfType<JsonConfigurationSource>()
                    .ToList()
            )
            {
                builder.Configuration.Sources.Remove(source);
            }
        }

        ParseAndApplyArgs(
            builder,
            args,
            out bool resetSearchExport,
            out bool resetSearchIndex,
            out bool migrate
        );

        ConfigureKestrel(builder);

        AddShortIds(builder);
        PostConfigureJsonOptions(builder);

        AddDataProtection(builder);

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(
                ApiScopePolicy,
                policy => policy.AddRequirements(new ScopeRequirement(Scopes.Api))
            );
        });
        builder.Services.AddAuthentication();

        builder.Services.AddHealthChecks().AddDbContextCheck<ApplicationDbContext>();

        builder.Services.AddControllersWithViews();
        McpServerInfoOptions mcpServerInfoOptions = new();
        builder
            .Configuration.GetSection(McpServerInfoOptions.SectionPath)
            .Bind(mcpServerInfoOptions);
        builder.Services.AddReciplexMcp(mcpServerInfoOptions);

        builder.Services.AddSingleton<IClock>(SystemClock.Instance);
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);

        AddAntiforgery(builder);

        SearchExporterOptions searchExporterOptions = new();
        builder
            .Configuration.GetSection(SearchExporterOptions.SectionPath)
            .Bind(searchExporterOptions);
        MeilisearchRequestClassifier searchRequestClassifier = new(
            $"{searchExporterOptions.IndexPrefix}{SearchIndexNames.RecipesBaseUid}"
        );

        builder.AddSqlite3ApplicationDbContext();
        builder.AddSearch(
            additionalSearchMessageHandlers: (handlers, _) =>
            {
                handlers.Add(
                    new HttpMetricsClientEnricherHandler(
                        "Meilisearch",
                        searchRequestClassifier.GetTags
                    )
                );
            }
        );

        builder.Services.Configure<RoutingOptions>(
            builder.Configuration.GetSection(RoutingOptions.SectionPath)
        );

        builder.AddOpenIdConnect();

        ConfigureMetrics(builder);
        ConfigureRateLimiting(builder);

        var app = builder.Build();

        if (migrate)
        {
            await RunMigrationsAsync(app);
            return;
        }

        await RunStartupServices(app);

        if (resetSearchExport)
        {
            await RunResetSearchExportAsync(app);
            return;
        }
        else if (resetSearchIndex)
        {
            await RunResetSearchIndexAsync(app);
            return;
        }

        app.MapHealthChecks("/api/healthz"); // map early in the pipeline

        UseContentSecurityHeaders(app);

        UseRedirectOnError(app);
        app.UseAuthentication();

        app.UseHsts();
        UseProxySupport(app);
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapProtectedResourceMetadata(McpEndpointExtensions.Path);
        app.MapGet("/.well-known/{**path}", () => Results.NotFound());
        app.MapGroup("/api/v1").MapControllers().RequireAuthorization(ApiScopePolicy);
        app.MapReciplexMcp();
        app.MapStaticAssets();
        app.MapFallbackToFile("index.html");

        app.Run();
    }

    /// <summary>
    /// Customizes the kestrel server for the application
    /// </summary>
    /// <param name="builder">application builder</param>
    private static void ConfigureKestrel(WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false; // block server header since that leaks info about the runtime.
        });
    }

    /// <summary>
    /// Runs all <see cref="IRunBeforeAppStartup" /> registered in the application
    /// </summary>
    /// <param name="app">the application</param>
    private static async Task RunStartupServices(WebApplication app)
    {
        var toRunBeforeStart = app.Services.GetServices<IRunBeforeAppStartup>();
        foreach (IRunBeforeAppStartup service in toRunBeforeStart)
        {
            await service.RunBeforeStartupAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// Applies all pending database migrations, then exits without starting the web server.
    /// </summary>
    /// <param name="app">the built application</param>
    private static async Task RunMigrationsAsync(WebApplication app)
    {
        SqliteApplicationDbContextOptions options = app
            .Services.GetRequiredService<IOptions<SqliteApplicationDbContextOptions>>()
            .Value;

        if (!options.Enable)
        {
            Console.WriteLine("SQLite is disabled; cannot run migrations.");
            Environment.Exit(-1);
        }

        IDbContextFactory<ApplicationDbContext> dbFactory = app.Services.GetRequiredService<
            IDbContextFactory<ApplicationDbContext>
        >();

        await using ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync(
            CancellationToken.None
        );

        List<string> pendingMigrations =
        [
            .. await dbContext.Database.GetPendingMigrationsAsync(CancellationToken.None),
        ];

        Console.WriteLine($"Applying {pendingMigrations.Count} pending migration(s)...");

        await dbContext.Database.MigrateAsync(CancellationToken.None);

        Console.WriteLine("Database migrations applied.");
    }

    /// <summary>
    /// Resets search export tracking state so the search index is rebuilt on the next run,
    /// then exits without starting the web server.
    /// </summary>
    /// <param name="app">the built application</param>
    private static async Task RunResetSearchExportAsync(WebApplication app)
    {
        IRecipeSearchExportStatusRepository repository =
            app.Services.GetRequiredService<IRecipeSearchExportStatusRepository>();

        Console.WriteLine("Resetting search export statuses...");

        SearchExportResetResult result = await repository.ResetAllTrackingStatusesAsync(
            CancellationToken.None
        );

        Console.WriteLine($"Reset {result.PendingExtractionCount} row(s) to pending extraction.");
        Console.WriteLine($"Kept {result.PendingDeleteCount} row(s) queued for deletion.");
    }

    /// <summary>
    /// Drops the search index and waits for the deletion to finish, then resets search export
    /// tracking state so the index is rebuilt from scratch on the next run. Exits without
    /// starting the web server.
    /// </summary>
    /// <param name="app">the built application</param>
    private static async Task RunResetSearchIndexAsync(WebApplication app)
    {
        ISearchIndexRepository searchIndexRepository =
            app.Services.GetRequiredService<ISearchIndexRepository>();

        if (!searchIndexRepository.IsEnabled())
        {
            Console.WriteLine("Search export is disabled; cannot drop the search index.");
            Environment.Exit(-1);
        }

        Console.WriteLine("Dropping search index...");

        if (!await searchIndexRepository.DeleteIndexAsync(CancellationToken.None))
        {
            Console.WriteLine("Failed to drop the search index. Export tracking was not reset.");
            Environment.Exit(-1);
        }

        await RunResetSearchExportAsync(app);
    }

    /// <summary>
    /// Customizes json options for the application
    /// </summary>
    /// <param name="builder">the application builder</param>
    private static void PostConfigureJsonOptions(WebApplicationBuilder builder)
    {
        builder.Services.PostConfigure<JsonOptions>(jsonOptions =>
        {
            jsonOptions.SerializerOptions.DefaultIgnoreCondition = System
                .Text
                .Json
                .Serialization
                .JsonIgnoreCondition
                .WhenWritingNull;

            jsonOptions.SerializerOptions.Converters.Add(new NodaInstantJsonConverter());
        });
    }

    /// <summary>
    /// Configures the web pipeline's proxy settings
    /// </summary>
    /// <param name="app">the web pipeline whose proxy settings will be mutated</param>
    private static void UseProxySupport(WebApplication app)
    {
        RoutingOptions routingOptions = new();
        app.Configuration.Bind(RoutingOptions.SectionPath, routingOptions);

        if (routingOptions.InsecureTrustProxy)
        {
            var fwdOptions = new ForwardedHeadersOptions
            {
                ForwardedHeaders =
                    ForwardedHeaders.XForwardedFor
                    | ForwardedHeaders.XForwardedProto
                    | ForwardedHeaders.XForwardedHost,
            };

            fwdOptions.KnownIPNetworks.Clear();
            fwdOptions.KnownProxies.Clear();

            app.UseForwardedHeaders(fwdOptions);
        }
        else
        {
            app.UseHttpsRedirection();
        }
    }

    /// <summary>
    /// Adds content security headers to the application
    /// </summary>
    /// <param name="app">the web pipeline to add the headers to</param>
    private static void UseContentSecurityHeaders(WebApplication app)
    {
        app.Use(
            async (context, next) =>
            {
                context.Response.Headers.Append("X-Frame-Options", "DENY");
                context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
                context.Response.Headers.Append(
                    "Referrer-Policy",
                    "strict-origin-when-cross-origin"
                );
                context.Response.Headers.Append(
                    "Permissions-Policy",
                    "geolocation=(), camera=(), microphone=()"
                );

                await next();
            }
        );
    }

    /// <summary>
    /// Adds and configures antiforgery services
    /// </summary>
    /// <param name="builder">the application builder</param>
    private static void AddAntiforgery(WebApplicationBuilder builder)
    {
        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-XSRF-TOKEN";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
    }

    /// <summary>
    /// Adds asp.net data protection to the application
    /// </summary>
    /// <param name="builder">app builder</param>
    private static void AddDataProtection(WebApplicationBuilder builder)
    {
        DataProtectionOptions? configOptions = builder
            .Configuration.GetSection(DataProtectionOptions.SectionPath)
            .Get<DataProtectionOptions>();

        IDataProtectionBuilder dpBuilder = builder.Services.AddDataProtection();

        if (!string.IsNullOrWhiteSpace(configOptions?.KeyStorageDirectory))
        {
            dpBuilder = dpBuilder.PersistKeysToFileSystem(
                new DirectoryInfo(configOptions.KeyStorageDirectory)
            );
        }

        if (
            !string.IsNullOrWhiteSpace(configOptions?.EncryptionCertificate)
            && !string.IsNullOrWhiteSpace(configOptions?.EncryptionPrivateKey)
        )
        {
            X509Certificate2 x509Cert = X509Certificate2.CreateFromPemFile(
                configOptions.EncryptionCertificate,
                configOptions.EncryptionPrivateKey
            );

            dpBuilder.ProtectKeysWithCertificate(x509Cert);
        }
        else if (!(configOptions?.InsecureDisableEncryption ?? false))
        {
            throw new InvalidOperationException(
                "no encryption certificate provided to protect data protect keys. If this is intentional then disable encryption."
            );
        }
    }

    /// <summary>
    /// Adds short id mapping to the container
    /// </summary>
    /// <param name="builder">app builder</param>
    /// <returns><paramref name="builder"/> with short id services added</returns>
    private static void AddShortIds(WebApplicationBuilder builder)
    {
        builder.Services.Configure<AppShortIdOptions>(
            builder.Configuration.GetSection(AppShortIdOptions.SectionPath)
        );
        builder.Services.AddSingleton<IStringIdProvider, SquidsStringIdProvider>();
        builder.Services.AddSingleton(provider =>
        {
            IOptions<AppShortIdOptions> options = provider.GetRequiredService<
                IOptions<AppShortIdOptions>
            >();

            SqidsOptions sqidsOptions = new();
            sqidsOptions.MinLength = options.Value.MinLength ?? sqidsOptions.MinLength;
            sqidsOptions.Alphabet = options.Value.Alphabet ?? sqidsOptions.Alphabet;

            if (options.Value.Banned is not null)
            {
                foreach (string word in options.Value.Banned)
                {
                    sqidsOptions.BlockList.Add(word);
                }
            }

            return new SqidsEncoder<long>(sqidsOptions);
        });
    }

    /// <summary>
    /// registers the default application error handler which redirects
    /// the user to `/app-error` on failure.
    /// </summary>
    /// <param name="application">the web application</param>
    /// <returns><paramref name="application"/></returns>
    private static void UseRedirectOnError(WebApplication application)
    {
        application.UseExceptionHandler(exceptionHandlerApp =>
        {
            exceptionHandlerApp.Run(async context =>
            {
                context.Response.Redirect("/app-error");
                await Task.CompletedTask;
            });
        });
    }

    /// <summary>
    /// Configures metric exportation to the victoria metrics instance
    /// </summary>
    /// <param name="builder">the web application builder for the application from which metrics will be exported</param>
    /// <exception cref="InvalidOperationException">thrown if metric exporting is enabled but no path is specified</exception>
    private static void ConfigureMetrics(WebApplicationBuilder builder)
    {
        AppMetricsOptions appMetricsOptions = new();
        builder.Configuration.GetSection(AppMetricsOptions.SectionPath).Bind(appMetricsOptions);

        if (!appMetricsOptions.Enable)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(appMetricsOptions.ExportUri))
        {
            throw new InvalidOperationException(
                "must specify the path to the victoria metric server"
            );
        }

        builder
            .Services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                if (!string.IsNullOrWhiteSpace(appMetricsOptions.ServiceName))
                {
                    resource.AddService(appMetricsOptions.ServiceName);
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddProcessInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddMeter("Reciplex.*")
                    .AddMeter("Microsoft.EntityFrameworkCore")
                    .AddMeter("Experimental.ModelContextProtocol")
                    .AddOtlpExporter(options =>
                    {
                        // Pointing to VictoriaMetrics OTLP ingest endpoint
                        options.Endpoint = new Uri(appMetricsOptions.ExportUri);
                        options.Protocol = OpenTelemetry.Exporter.OtlpExportProtocol.HttpProtobuf;
                    });
            });
    }

    /// <summary>
    /// Adds rate limiting to the application if enabled
    /// </summary>
    /// <param name="builder">the app builder</param>
    private static void ConfigureRateLimiting(WebApplicationBuilder builder)
    {
        AppRateLimitingOptions appRateLimiting = new();
        builder.Configuration.GetSection(AppRateLimitingOptions.SectionPath).Bind(appRateLimiting);

        builder.Services.AddRateLimiter(options =>
        {
            var authenticatedLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
                httpContext =>
                {
                    var credentials = httpContext.OpenIdConnectCredentials();
                    if (credentials != null && appRateLimiting.Enable)
                    {
                        return RateLimitPartition.GetSlidingWindowLimiter(
                            partitionKey: $"user_{credentials.Value.Authority}_{credentials.Value.Subject}",
                            factory: _ => new SlidingWindowRateLimiterOptions
                            {
                                PermitLimit = appRateLimiting.AuthUserMaxRequests,
                                Window = TimeSpan.FromSeconds(
                                    appRateLimiting.AuthUserWindowSeconds
                                ),
                                SegmentsPerWindow = appRateLimiting.AuthUserWindowSegments,
                                QueueLimit = 0,
                            }
                        );
                    }

                    return RateLimitPartition.GetNoLimiter("authenticated_bypass");
                }
            );
            var globalAnonLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
                httpContext =>
                {
                    var credentials = httpContext.OpenIdConnectCredentials();
                    if (credentials == null && appRateLimiting.Enable)
                    {
                        return RateLimitPartition.GetTokenBucketLimiter(
                            partitionKey: "global_anon",
                            factory: _ => new TokenBucketRateLimiterOptions
                            {
                                TokenLimit = appRateLimiting.GlobalBucketMaxTokens,
                                TokensPerPeriod = appRateLimiting.GlobalBucketReplenishRate,
                                ReplenishmentPeriod = TimeSpan.FromSeconds(
                                    appRateLimiting.GlobalBucketReplenishPeriodSeconds
                                ),
                                AutoReplenishment = true,
                                QueueLimit = 0,
                            }
                        );
                    }

                    return RateLimitPartition.GetNoLimiter("anon_bypass");
                }
            );

            var perIpAnonLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                var credentials = httpContext.OpenIdConnectCredentials();
                if (credentials == null && appRateLimiting.Enable)
                {
                    string ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey: $"anon_ip_{ip}",
                        factory: _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = appRateLimiting.PerIpMaxRequests,
                            Window = TimeSpan.FromSeconds(appRateLimiting.PerIpWindowSeconds),
                            QueueLimit = 0,
                        }
                    );
                }

                return RateLimitPartition.GetNoLimiter("anon_bypass");
            });

            // Chain all three limiters together into GlobalLimiter
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                authenticatedLimiter,
                globalAnonLimiter,
                perIpAnonLimiter
            );

            options.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.HttpContext.Response.WriteAsync("Too many requests.", token);
            };
        });
    }

    /// <summary>
    /// Parses arguments and applies them to the builder
    /// </summary>
    /// <param name="args">Incoming program arguments</param>
    /// <param name="builder">The builder to apply the arguments to</param>
    /// <param name="resetSearchExport">Whether the search export reset command was requested.</param>
    /// <param name="resetSearchIndex">Whether the search index reset command was requested.</param>
    /// <param name="migrate">Whether the database migration command was requested.</param>
    /// <remarks>This method will exit the application on parse failure. It assumes control over the whole program.</remarks>
    private static void ParseAndApplyArgs(
        WebApplicationBuilder builder,
        string[] args,
        out bool resetSearchExport,
        out bool resetSearchIndex,
        out bool migrate
    )
    {
        bool eatArg = false;
        bool seenConfig = false;
        resetSearchExport = false;
        resetSearchIndex = false;
        migrate = false;

        if (
            !args.Any(arg =>
                arg == "--noArgs" || arg.StartsWith("--noArgs=", StringComparison.Ordinal)
            )
        )
        {
            // Add custom config paths from command line
            for (int i = 0; i < args.Length; i++)
            {
                if (eatArg)
                {
                    eatArg = false;
                    continue;
                }

                if (args[i] == "-R")
                {
                    if (seenConfig)
                    {
                        Console.WriteLine("-R must come before -C, -c, or -E arguments");
                        Environment.Exit(-1);
                    }

                    builder.Configuration.Sources.Clear();
                    continue;
                }

                // Optional config, little c
                if (args[i] == "-c" && i + 1 < args.Length)
                {
                    seenConfig = true;
                    string additionalConfigPath = args[i + 1];

                    builder.Configuration.AddJsonFile(
                        additionalConfigPath,
                        optional: true,
                        reloadOnChange: true
                    );
                    eatArg = true;
                    continue;
                }

                // Mandatory config, big C
                if (args[i] == "-C" && i + 1 < args.Length)
                {
                    string additionalConfigPath = args[i + 1];
                    seenConfig = true;
                    builder.Configuration.AddJsonFile(
                        additionalConfigPath,
                        optional: false,
                        reloadOnChange: true
                    );
                    eatArg = true;
                    continue;
                }

                // -E enables environment variables sourced configuration
                if (args[i] == "-E")
                {
                    seenConfig = true;
                    // add env variables
                    builder.Configuration.AddEnvironmentVariables(prefix: "RCX_");
                    continue;
                }

                // Resets search export tracking state and exits without starting the server
                if (args[i] == "--reset-search-export")
                {
                    resetSearchExport = true;
                    continue;
                }

                // Drops the search index and resets search export tracking state, then exits
                if (args[i] == "--reset-search-index")
                {
                    resetSearchIndex = true;
                    continue;
                }

                // Applies pending database migrations and exits without starting the server
                if (args[i] == "--migrate")
                {
                    migrate = true;
                    continue;
                }

                Console.WriteLine($"Unknown argument: {args[i]}");
                Environment.Exit(-1);
            }

            if (resetSearchExport && resetSearchIndex)
            {
                Console.WriteLine(
                    "--reset-search-export and --reset-search-index cannot be used together"
                );
                Environment.Exit(-1);
            }

            if (migrate && (resetSearchExport || resetSearchIndex))
            {
                Console.WriteLine(
                    "--migrate cannot be used with --reset-search-export or --reset-search-index"
                );
                Environment.Exit(-1);
            }
        }
    }
}
