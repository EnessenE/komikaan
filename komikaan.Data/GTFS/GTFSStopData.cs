using System.Text.Json.Serialization;
using komikaan.GTFS.Models.Static.Enums;

namespace komikaan.Data.GTFS
{
    public class GTFSStopData
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public string Zone { get; set; }
        public string LocationType { get; set; }
        public string ParentStation { get; set; }
        public string PlatformCode { get; set; }
        public string DataOrigin { get; set; }
        public DateTime LastUpdated { get; set; }
        public string StopScheduleRelationship { get; set; }
        public string TripScheduleRelationship { get; set; }
        public IEnumerable<GTFSRoute>? Routes { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public ExtendedRouteType StopType { get; set; }
        public IEnumerable<GTFSStopTime>? Departures { get; set; }
        public IEnumerable<GTFSStopData>? RelatedStops { get; set; }
        public IEnumerable<GTFSStopData>? MergedStops { get; set; }
        public Guid PrimaryStop { get; set; }

        /// <summary>Municipality/city derived from the coordinates (see get_place_info).</summary>
        public string? Place { get; set; }

        /// <summary>Province/region of the place.</summary>
        public string? Province { get; set; }

        /// <summary>ISO 3166-1 alpha-3 country code of the place, for rendering a flag emoji.</summary>
        public string? Country { get; set; }
    }
}
