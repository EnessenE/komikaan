using komikaan.Models;

namespace komikaan.Services
{
    /// <summary>
    /// Combines the broker's view of the queue with what the supplier table says is in flight, so
    /// one call answers "is the import pipeline moving, and if not where is it stuck".
    /// </summary>
    public sealed class ImportPipelineStatusProvider
    {
        private const double StaleRatioThreshold = 2d;
        private const string ImportingStatePrefix = "Importing";

        private readonly QueueInspector _queue;
        private readonly FeedFreshnessCache _cache;

        public ImportPipelineStatusProvider(QueueInspector queue, FeedFreshnessCache cache)
        {
            _queue = queue;
            _cache = cache;
        }

        public async Task<FeedQueueStatus> GetStatusAsync(CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            var snapshot = await _queue.InspectAsync(cancellationToken).ConfigureAwait(false);
            var feeds = _cache.Feeds;
            var pending = feeds.Where(feed => feed.DownloadPending).ToList();

            var oldestPendingSeconds = pending
                .Select(feed => feed.PendingRequestAgeSeconds(now))
                .Where(age => age is not null)
                .Select(age => age!.Value)
                .DefaultIfEmpty(0d)
                .Max();

            return new FeedQueueStatus
            {
                BrokerReachable = snapshot.Error is null,
                BrokerError = snapshot.Error,
                Messages = snapshot.Error is null ? snapshot.Messages : null,
                Consumers = snapshot.Error is null ? snapshot.Consumers : null,
                PendingRequests = pending.Count,
                StaleFeeds = feeds.Count(feed => feed.StalenessRatio(now) > StaleRatioThreshold),
                OldestPendingRequestAge = oldestPendingSeconds > 0d
                    ? TimeSpan.FromSeconds(oldestPendingSeconds)
                    : null,
                Importing = feeds
                    .Where(feed => feed.State is not null
                                   && feed.State.StartsWith(ImportingStatePrefix, StringComparison.OrdinalIgnoreCase))
                    .Select(feed => new FeedImportProgress
                    {
                        Name = feed.Name,
                        State = feed.State,
                        StartedAt = feed.LastImportStart,
                        RunningFor = feed.LastImportStart is null
                            ? null
                            : now - feed.LastImportStart.Value
                    })
                    .ToList()
            };
        }
    }
}
