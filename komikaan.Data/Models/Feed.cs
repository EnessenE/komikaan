using komikaan.Common.Enums;

namespace komikaan.Data.Models
{
    public class Feed
    {
        public string Name { get; set; }
        public string Credits { get; set; }
        public TimeSpan Interval { get; set; }
        public DateTimeOffset? LastChecked { get; set; }
        public string State { get; set; }
        public DateTimeOffset? LastCheckFailure { get; set; } // last_check_failure

        public DateTimeOffset? LastImportStart { get; set; }  // last_import_start
        public DateTimeOffset? LastImportSuccess { get; set; } // last_import_success
        public DateTimeOffset? LastImportFailure { get; set; } // last_import_failure

        /// <summary>Lifecycle, straight from import_status.</summary>
        public ImportStatus? ImportStatus { get; set; }

        /// <summary>Progress text of a running import.</summary>
        public string? CurrentActivity { get; set; }

        public Guid? ActiveImportId { get; set; }

        public DateTimeOffset? ImportRequestedAt { get; set; }
        public DateTimeOffset? ImportStartedAt { get; set; }
        public DateTimeOffset? ImportFinishedAt { get; set; }
        public TimeSpan? ImportDuration { get; set; }
        public DateTimeOffset? LastSuccessAt { get; set; }
        public DateTimeOffset? LastFailureAt { get; set; }
        public string? LastFailureReason { get; set; }
        public DateTimeOffset? LastPolledAt { get; set; }
        public DateTimeOffset? LastPollFailedAt { get; set; }
        public string? LastPollError { get; set; }
        public DateTimeOffset? UpstreamModifiedAt { get; set; }

        public bool DownloadPending { get; set; }
        public int Agencies { get; set; }
        public int Routes { get; set; }
        public int Stops { get; set; }
        public int Trips { get; set; }
        public int Alerts { get; set; }
        public int Vehicles { get; set; }
        public bool RealTime { get; set; }
    }

}
