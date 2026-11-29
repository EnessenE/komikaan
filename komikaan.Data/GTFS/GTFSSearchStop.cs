using System.Text.Json.Serialization;

namespace komikaan.Data.GTFS
{
    public class GTFSSearchStop : GTFSStop
    {
        [JsonIgnore]
        public double[][] Coordinates { get; set; }
        public List<SimpleCoordinate> AdjustedCoordinates { get; set; } = new List<SimpleCoordinate>();

        /// <summary>Municipality/city derived from the coordinates (NL gemeente or worldwide GADM level 2).</summary>
        public string? Place { get; set; }

        /// <summary>Province/region of the place (nl_gemeenten.provincie or GADM level 1).</summary>
        public string? Province { get; set; }

        /// <summary>ISO 3166-1 alpha-3 country code of the place, for rendering a flag emoji.</summary>
        public string? Country { get; set; }
    }
}


public class SimpleCoordinate
{
    public double Longitude { get; set; }
    public double Latitude { get; set; }
}
