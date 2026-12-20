using komikaan.Interfaces;
using komikaan.Models;

namespace komikaan.Services
{
    /// <summary>
    /// Holds the last known freshness of every supplier, refreshed on a timer.
    /// </summary>
    /// <remarks>
    /// Both the Prometheus gauges and <c>GET v1/feeds/queue</c> read from here, so a scrape and a
    /// page view cannot disagree, and neither of them hits the database inline. A failed refresh
    /// keeps the previous snapshot: stale metrics are better than a metrics endpoint that throws.
    /// </remarks>
    public sealed class FeedFreshnessCache
    {
        private readonly IGTFSContext _gtfs;
        private readonly ILogger<FeedFreshnessCache> _logger;
        private readonly SemaphoreSlim _refreshGate = new(1, 1);

        private IReadOnlyList<FeedFreshness> _feeds = [];
        private DateTimeOffset? _refreshedAt;

        public FeedFreshnessCache(IGTFSContext gtfs, ILogger<FeedFreshnessCache> logger)
        {
            _gtfs = gtfs;
            _logger = logger;
        }

        public IReadOnlyList<FeedFreshness> Feeds => _feeds;

        public DateTimeOffset? RefreshedAt => _refreshedAt;

        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Exceptions",
            "AV1210:Catch a specific exception instead of Exception",
            Justification = "A metrics refresh must never take the host down: BackgroundService stops the host on an unhandled exception, and the failure modes here are whatever Postgres and the network can produce.")]
        public async Task RefreshAsync(CancellationToken cancellationToken)
        {
            if (!await _refreshGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            try
            {
                var feeds = await _gtfs.GetFeedFreshnessAsync().ConfigureAwait(false);
                _feeds = feeds.ToList();
                _refreshedAt = DateTimeOffset.UtcNow;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Could not refresh feed freshness, keeping the previous snapshot");
            }
            finally
            {
                _refreshGate.Release();
            }
        }
    }
}
