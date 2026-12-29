using Microsoft.Extensions.Logging;
using Reciplex.Server.Abstractions;
using Reciplex.Server.Database.SearchIndexTrackingDomain;
using Reciplex.Server.SearchExporter.Loggers;

namespace Reciplex.Server.SearchExporter;

/// <summary>
/// renews lease rows
/// </summary>
/// <param name="recipeSearchExportStatusRepository">repository storing search status rows</param>
/// <param name="logger">logger for this class</param>
/// <param name="timeProvider">time provider for scheduling</param>
public sealed class LeaseRenewer(
    IRecipeSearchExportStatusRepository recipeSearchExportStatusRepository,
    ILogger<LeaseRenewer> logger,
    TimeProvider timeProvider
)
{
    /// <summary>
    /// Runs a lease renewal loop
    /// </summary>
    /// <param name="leaseToken">lease token</param>
    /// <param name="ids">set of ids to renew</param>
    /// <param name="leaseExpireWindow">the window after which the lease expires</param>
    /// <param name="frequency">the cadence of lease renewal</param>
    /// <param name="maxRetries">max number of tries</param>
    /// <param name="ct">async cancellation token</param>
    /// <returns>task that resolves on cancellation or when there are no more leases</returns>
    public async Task ExecuteAsync(
        string leaseToken,
        List<long> ids,
        TimeSpan leaseExpireWindow,
        TimeSpan frequency,
        int maxRetries,
        CancellationToken ct
    )
    {
        int retry = 0;
        JitteredInterval interval = new(frequency, TimeSpan.FromSeconds(1), timeProvider);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await interval.WaitAsync(ct);
                if (
                    await recipeSearchExportStatusRepository.RenewLeasesAsync(
                        ids,
                        leaseToken,
                        leaseExpireWindow,
                        ct
                    ) != ids.Count
                )
                {
                    return;
                }
                retry = 0;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                retry++;
                if (retry > maxRetries)
                {
                    logger.Error_MaxLeaseRenewAttempt(retry, ex);
                    return;
                }
                else
                {
                    logger.Warning_LeaseRenewAttemptFailed(retry, ex);
                }
            }
        }
    }
}
