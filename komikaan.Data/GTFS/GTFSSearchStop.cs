using System.Text.Json.Serialization;

namespace komikaan.Data.GTFS
{
    public class GTFSSearchStop : GTFSStop
    {
        [JsonIgnore]
        public double[][] Coordinates { get; set; }
        public List<SimpleCoordinate> AdjustedCoordinates { get; set; } = new List<SimpleCoordinate>();

        /// <summary>Dutch municipality (gemeente) derived from the coordinates, if in NL.</summary>
        public string? Place { get; set; }
    }
}


public class SimpleCoordinate
{
    public double Longitude { get; set; }
    public double Latitude { get; set; }
}
