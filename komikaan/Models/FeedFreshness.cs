using komikaan.Common.Enums;
using StatusEnum = komikaan.Common.Enums.ImportStatus;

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

        /// <summary>
        /// Lifecycle from <c>import_status</c>. This is the field new code should read;
        /// <see cref="DownloadPending"/> stays only so an older web app keeps rendering.
        /// </summary>
        public ImportStatus? ImportStatus { get; init; }

        public Guid? ActiveImportId { get; init; }

        /// <summary>Progress text of a running import. Display only; never read by logic.</summary>
        public string? CurrentActivity { get; init; }

        /// <summary>When the current request was queued, which is the age that matters while pending.</summary>
        public DateTimeOffset? ImportRequestedAt { get; init; }

        public DateTimeOffset? ImportStartedAt { get; init; }

        public DateTimeOffset? LastSuccessAt { get; init; }

        public DateTimeOffset? LastFailureAt { get; init; }

        public string? LastFailureReason { get; init; }

        public DateTimeOffset? LastPolledAt { get; init; }

        public DateTimeOffset? LastPollFailedAt { get; init; }

        public string? LastPollError { get; init; }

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
            var lastSuccess = LastSuccessAt ?? LastImportSuccess;
            return lastSuccess is null ? null : (now - lastSuccess.Value).TotalSeconds;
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
        /// True while a request is queued or running.
        /// </summary>
        /// <remarks>
        /// No longer falls back to the legacy download_pending flag. That flag was only cleared on a
        /// successful import, so it stayed true on everything that had ever failed: the queue
        /// endpoint reported 22 pending requests against 4 real ones. The column is non-null since
        /// the migration, so the fallback can only make the number wrong.
        /// </remarks>
        public bool IsPending => ImportStatus is StatusEnum.Queued or StatusEnum.Running;

        /// <summary>True while a harvester is actually working on the import.</summary>
        public bool IsRunning => ImportStatus == StatusEnum.Running;

        /// <summary>
        /// Age of the outstanding import request, when one is pending. This is
        /// <c>import_requested_at</c>, the moment the request was queued - not the last poll time,
        /// which the old code used and which drifts away from the request as soon as anything else
        /// touches the row.
        /// </summary>
        public double? PendingRequestAgeSeconds(DateTimeOffset now)
        {
            if (!IsPending)
            {
                return null;
            }

            var requestedAt = ImportRequestedAt ?? LastChecked;
            if (requestedAt is null)
            {
                return null;
            }

            return (now - requestedAt.Value).TotalSeconds;
        }
    }
}
