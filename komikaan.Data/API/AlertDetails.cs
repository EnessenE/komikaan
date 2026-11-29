using komikaan.Data.GTFS;

namespace komikaan.Data.API
{
    /// <summary>
    /// Full detail view of one service alert: the alert itself, its active
    /// periods, the affected entities (routes/stops/agencies), its change
    /// history (log book), and downsampled shapes for the mini map.
    /// </summary>
    public class AlertDetails
    {
        public GTFSAlert? Alert { get; set; }
        public IEnumerable<AlertActivePeriod> Periods { get; set; } = Enumerable.Empty<AlertActivePeriod>();
        public IEnumerable<AlertEntityInfo> Entities { get; set; } = Enumerable.Empty<AlertEntityInfo>();
        public IEnumerable<AlertHistoryEntry> History { get; set; } = Enumerable.Empty<AlertHistoryEntry>();
        public IEnumerable<AlertMapPoint> MapShapes { get; set; } = Enumerable.Empty<AlertMapPoint>();
    }

    public class AlertActivePeriod
    {
        public string Id { get; set; } = string.Empty;
        public string DataOrigin { get; set; } = string.Empty;
        public DateTimeOffset? StartTime { get; set; }
        public DateTimeOffset? EndTime { get; set; }
        public DateTimeOffset LastUpdated { get; set; }
    }

    public class AlertEntityInfo
    {
        public string? AgencyId { get; set; }
        public string? AgencyName { get; set; }
        public string? RouteId { get; set; }
        public string? RouteShortName { get; set; }
        public string? RouteLongName { get; set; }
        public string? RouteColor { get; set; }
        public string? RouteTextColor { get; set; }
        public int? RouteType { get; set; }
        public string? TripId { get; set; }
        public string? StopId { get; set; }
        public string? StopName { get; set; }
        public double? StopLatitude { get; set; }
        public double? StopLongitude { get; set; }
        public long? StopType { get; set; }
    }

    public class AlertHistoryEntry
    {
        public long InternalId { get; set; }
        public string AlertId { get; set; } = string.Empty;
        public string DataOrigin { get; set; } = string.Empty;
        public DateTimeOffset ChangedAt { get; set; }
        public string ChangeType { get; set; } = string.Empty;
        public string? Field { get; set; }
        public string? OldValue { get; set; }
        public string? NewValue { get; set; }
        public string? Snapshot { get; set; }
    }

    public class AlertMapPoint
    {
        public string ShapeId { get; set; } = string.Empty;
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public long Sequence { get; set; }
        public string? RouteColor { get; set; }
        public string? RouteShortName { get; set; }
    }
}
