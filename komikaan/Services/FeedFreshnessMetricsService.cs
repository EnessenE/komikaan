using System.Diagnostics.Metrics;
using komikaan.Models;

namespace komikaan.Services
{
    /// <summary>
    /// Publishes feed staleness as Prometheus gauges.
    /// </summary>
    /// <remarks>
    /// These exist because "Import pending" looks identical whether the import finished ten
    /// minutes ago or is a week overdue, and one supplier once sat wedged for 29 days with nobody
    /// noticing. Staleness in polling intervals is the number worth alerting on: 1 is normal,
    /// above 2 means at least one import was missed, and it means the same thing for a feed polled
    /// every 12 hours and one polled daily.
    /// </remarks>
    public sealed class FeedFreshnessMetricsService : BackgroundService
    {
        private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(30);

        private readonly FeedFreshnessCache _cache;
        private readonly ILogger<FeedFreshnessMetricsService> _logger;

        public FeedFreshnessMetricsService(
            Meter meter,
            FeedFreshnessCache cache,
            ILogger<FeedFreshnessMetricsService> logger)
        {
            _cache = cache;
            _logger = logger;

            meter.CreateObservableGauge(
                "komikaan.feed.staleness",
                () => Observe((feed, now) => feed.StalenessSeconds(now)),
                "s",
                "Seconds since the supplier last imported its static timetable.");

            meter.CreateObservableGauge(
                "komikaan.feed.staleness_ratio",
                () => Observe((feed, now) => feed.StalenessRatio(now)),
                null,
                "Staleness in polling intervals; above 2 means an import was missed.");

            meter.CreateObservableGauge(
                "komikaan.feed.pending_request_age",
                () => Observe((feed, now) => feed.PendingRequestAgeSeconds(now)),
                "s",
                "How long a queued import request has been waiting for the harvester.");
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await _cache.RefreshAsync(stoppingToken).ConfigureAwait(false);

                try
                {
                    await Task.Delay(RefreshInterval, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            _logger.LogInformation("Feed freshness metrics stopped");
        }

        private IEnumerable<Measurement<double>> Observe(Func<FeedFreshness, DateTimeOffset, double?> selector)
        {
            var now = DateTimeOffset.UtcNow;

            foreach (var feed in _cache.Feeds)
            {
                var value = selector(feed, now);
                if (value is null)
                {
                    continue;
                }

                yield return new Measurement<double>(
                    value.Value,
                    new KeyValuePair<string, object?>("feed", feed.Name),
                    new KeyValuePair<string, object?>("state", feed.State ?? "unknown"));
            }
        }
    }
}
