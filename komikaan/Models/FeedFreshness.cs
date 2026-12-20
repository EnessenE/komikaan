namespace komikaan.Models
{
    /// <summary>
    /// How old a supplier's static timetable is, straight from <c>supplier_configurations</c>.
    /// </summary>
    /// <remarks>
    /// A feed can be weeks stale while its row still reads "Import pending", which is how one
    /// supplier sat wedged for 29 days without anyone noticing. The point of this type is that
    /// staleness is derived from the timestamps instead of being left to whoever looks at the
    /// table: the staleness gauges and the queue endpoint both read it.
    /// </remarks>
    public sealed class FeedFreshness
    {
        public string Name { get; init; } = string.Empty;

        public string? State { get; init; }

        public bool DownloadPending { get; init; }

        public DateTimeOffset? LastChecked { get; init; }

        public DateTimeOffset? LastImportStart { get; init; }

        public DateTimeOffset? LastImportSuccess { get; init; }

        public TimeSpan PollingRate { get; init; }

        /// <summary>
        /// Seconds since the last successful import. Null when the supplier has never imported,
        /// which is different from "imported a long time ago" and should not be reported as a
        /// number.
        /// </summary>
        public double? StalenessSeconds(DateTimeOffset now)
        {
            return LastImportSuccess is null ? null : (now - LastImportSuccess.Value).TotalSeconds;
        }

        /// <summary>
        /// Staleness expressed in polling intervals: 1 is normal, 2 already means an import was
        /// missed. This is the value to alert on, because the acceptable age differs per supplier
        /// (six hours for OpenOV, a day for the slow ones) and a raw age cannot express that.
        /// </summary>
        public double? StalenessRatio(DateTimeOffset now)
        {
            var staleness = StalenessSeconds(now);
            if (staleness is null || PollingRate <= TimeSpan.Zero)
            {
                return null;
            }

            return staleness.Value / PollingRate.TotalSeconds;
        }

        /// <summary>
        /// Age of the outstanding import request, when one is pending. The file detector stamps
        /// <c>last_checked</c> when it queues a request, so this is how long it has been waiting
        /// for the harvester to pick it up.
        /// </summary>
        public double? PendingRequestAgeSeconds(DateTimeOffset now)
        {
            if (!DownloadPending || LastChecked is null)
            {
                return null;
            }

            return (now - LastChecked.Value).TotalSeconds;
        }
    }
}
