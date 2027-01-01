using Microsoft.Extensions.Logging;
using Reciplex.Server.SearchExporter.SearchBackgroundTasks;

namespace Reciplex.Server.SearchExporter.Loggers;

static partial class RecipesThatFailToDeleteSearchBackgroundTaskLogger
{
    [LoggerMessage(
        LogLevel.Warning,
        "Failed while marking exhausted search delete rows as deleted"
    )]
    public static partial void Error_PurgingRecipesFailed(
        this ILogger<RecipesThatFailToDeleteSearchBackgroundTask> logger,
        Exception ex
    );
}
