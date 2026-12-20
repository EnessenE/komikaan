using System.Text.Json.Serialization;

namespace komikaan.Models
{
    /// <summary>
    /// State of the import pipeline: what is queued, who is consuming it, and what is importing
    /// right now.
    /// </summary>
    /// <remarks>
    /// Read-only and aggregate on purpose. The numbers come from a passive declare on the
    /// <c>harvesters</c> queue plus the supplier table, so answering "why is nothing importing?"
    /// no longer needs kubectl, rabbitmqctl and a log grep.
    /// </remarks>
    public sealed class FeedQueueStatus
    {
        public string Queue { get; init; } = "harvesters";

        /// <summary>
        /// False when the broker could not be reached; the counters are then advisory and
        /// <see cref="BrokerError"/> says why.
        /// </summary>
        public bool BrokerReachable { get; init; }

        public string? BrokerError { get; init; }

        public uint? Messages { get; init; }

        public uint? Consumers { get; init; }

        /// <summary>Suppliers with an import queued but not picked up yet.</summary>
        public int PendingRequests { get; init; }

        /// <summary>Suppliers whose data is more than two polling intervals old.</summary>
        public int StaleFeeds { get; init; }

        public TimeSpan? OldestPendingRequestAge { get; init; }

        public IEnumerable<FeedImportProgress> Importing { get; init; } = [];
    }

    /// <summary>
    /// A supplier the harvester is busy with. <see cref="RunningFor"/> is what tells a healthy
    /// two-minute import apart from one that has been going since this morning.
    /// </summary>
    public sealed class FeedImportProgress
    {
        public string Name { get; init; } = string.Empty;

        public string? State { get; init; }

        [JsonIgnore]
        public DateTimeOffset? StartedAt { get; init; }

        public TimeSpan? RunningFor { get; init; }
    }
}
