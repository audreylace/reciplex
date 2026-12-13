using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Reciplex.Server.Database.SearchIndexDomain;
using Reciplex.Server.Meilisearch;
using Reciplex.Server.SearchExporter.HostedServices;
using Reciplex.Server.SearchExporter.Options;
using Reciplex.Server.SearchExporter.Repositories;
using Reciplex.Server.SearchExporter.SearchBackgroundTasks;

namespace Reciplex.Server.SearchExporter;

/// <summary>
/// Configures application DB access for the program
/// </summary>
public static class WebApplicationBuilderExtensions
{
    /// <summary>
    /// Adds search services to the application builder
    /// </summary>
    /// <param name="builder">the application builder</param>
    /// <param name="additionalSearchMessageHandlers">delegate that when provided appends additional message handlers inside the resilience pipeline, so they run once per attempt including retries; this is required for per-attempt metrics enrichment</param>
    public static void AddSearch(
        this WebApplicationBuilder builder,
        Action<IList<DelegatingHandler>, IServiceProvider>? additionalSearchMessageHandlers = null
    )
    {
        builder.Services.Configure<SearchExporterOptions>(
            builder.Configuration.GetSection(SearchExporterOptions.SectionPath)
        );
        SearchExporterOptions configOptions = new();
        builder.Configuration.GetSection(SearchExporterOptions.SectionPath).Bind(configOptions);

        builder.Services.AddSingleton<SearchExporterMetrics>();
        builder.Services.AddHostedService<PurgeMarkedForDeletionHostedService>();
        builder.Services.AddHostedService<RecipeSearchHostedBackgroundService>();
        builder.Services.AddSingleton<IMeilisearchClient, MeilisearchClient>();
        IHttpClientBuilder httpClientBuilder = builder.Services.AddHttpClient<
            IMeilisearchClient,
            MeilisearchClient
        >(client =>
        {
            if (!configOptions.Enable)
            {
                return;
            }

            client.BaseAddress = new Uri(configOptions.Host);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                configOptions.AuthenticationToken
            );
        });

        httpClientBuilder.AddStandardResilienceHandler();
        httpClientBuilder.ConfigureAdditionalHttpMessageHandlers(
            (handlers, serviceProvider) =>
            {
                if (additionalSearchMessageHandlers is not null)
                {
                    additionalSearchMessageHandlers(handlers, serviceProvider);
                }
            }
        );

        builder.Services.AddSingleton<ISearchIndexRepository, MeilisearchIndexRepository>();
        builder.Services.AddSingleton<LeaseRenewer>();
        builder.Services.AddSingleton<RecipeSearchIndexExporterStrategy>();

        builder.Services.AddSingleton<ISearchBackgroundTask, RowsDeletionSearchBackgroundTask>();

        builder.Services.AddSingleton<
            ISearchBackgroundTask,
            RecipeLeaseBreakerSearchBackgroundTask
        >();
        builder.Services.AddSingleton<
            ISearchBackgroundTask,
            ChangedRecipeExporterSearchBackgroundTask
        >();
        builder.Services.AddSingleton<
            ISearchBackgroundTask,
            RecipesThatFailToDeleteSearchBackgroundTask
        >();
    }
}
