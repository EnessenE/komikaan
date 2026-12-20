using komikaan.Data.API;
﻿using komikaan.Data.GTFS;
using komikaan.Data.Models;
using komikaan.GTFS.Models.Static.Models;
using komikaan.Interfaces;
using komikaan.Models;
using komikaan.Services;
using Microsoft.AspNetCore.Mvc;

namespace komikaan.Controllers
{
    [ApiController]
    [Route("v1/feeds")]
    public class FeedsController : ControllerBase
    {
        private readonly ILogger<FeedsController> _logger;
        private readonly IGTFSContext _gtfs;
        private readonly ImportPipelineStatusProvider _pipeline;

        public FeedsController(ILogger<FeedsController> logger, IGTFSContext gtfs, ImportPipelineStatusProvider pipeline)
        {
            _logger = logger;
            _gtfs = gtfs;
            _pipeline = pipeline;
        }


        [HttpGet]
        public async Task<ActionResult<IEnumerable<Feed>>> GetFeedsAsync()
        {
            var feeds = await _gtfs.GetFeedsAsync();
            return Ok(feeds);
        }

        [HttpGet("names")]
        public async Task<ActionResult<IEnumerable<string>>> GetFeedNamesAsync()
        {
            var names = await _gtfs.GetFeedNamesAsync();
            return Ok(names);
        }

        [HttpGet("realtime-names")]
        public async Task<ActionResult<IEnumerable<string>>> GetRealtimeFeedNamesAsync()
        {
            var names = await _gtfs.GetRealtimeFeedNamesAsync();
            return Ok(names);
        }

        /// <summary>
        /// Returns the state of the import pipeline: what the harvester is busy with, how much is
        /// queued, and how many suppliers have drifted past their polling interval.
        /// </summary>
        [HttpGet("queue")]
        public async Task<ActionResult<FeedQueueStatus>> GetQueueAsync(CancellationToken cancellationToken)
        {
            var status = await _pipeline.GetStatusAsync(cancellationToken);
            return Ok(status);
        }

        /// <summary>
        /// Returns the coverage of every feed
        /// </summary>
        /// <returns></returns>
        [HttpGet("coverage")]
        public ActionResult<IReadOnlyList<CoverageDataPoint>> GetCoverage()
        {
            return Ok(_gtfs.GetCoverage()?.ToList() ?? (IReadOnlyList<CoverageDataPoint>)[]);
        }

        [HttpGet("{dataOrigin}/routes")]
        public async Task<ActionResult<IEnumerable<GTFSRoute>>> GetRoutesAsync(string dataOrigin)
        {
            var routes = await _gtfs.GetDataOriginRoutesAsync(dataOrigin);
            return Ok(routes ?? Enumerable.Empty<GTFSRoute>());
        }

        [HttpGet("{dataOrigin}/agencies")]
        public async Task<ActionResult<IEnumerable<DatabaseAgency>>> GetAgenciesAsync(string dataOrigin)
        {
            var data = await _gtfs.GetAgenciesAsync(dataOrigin);
            return Ok(data ?? Enumerable.Empty<DatabaseAgency>());
        }

        [HttpGet("{dataOrigin}/stops")]
        public async Task<ActionResult<IEnumerable<GTFSSearchStop>>> GetStopsAsync(string dataOrigin, [FromQuery] FeedViewportQuery query)
        {
            var stops = query.HasBounds
                ? await _gtfs.GetStopsInBoundsAsync(dataOrigin, query)
                : await _gtfs.GetStopsAsync(dataOrigin);
            return Ok(stops ?? Enumerable.Empty<GTFSSearchStop>());
        }

        [HttpGet("{dataOrigin}/shapes")]
        public async Task<ActionResult<IEnumerable<Shape>>> GetShapesAsync(string dataOrigin)
        {
            var shapes = await _gtfs.GetShapesAsync(dataOrigin);
            return Ok(shapes ?? Enumerable.Empty<Shape>());
        }

        [HttpGet("{dataOrigin}/positions")]
        public async Task<ActionResult<IEnumerable<KomIkaanVehiclePosition>>> GetPositionsAsync(string dataOrigin, [FromQuery] FeedViewportQuery query)
        {
            var positions = query.HasBounds
                ? await _gtfs.GetPositionsInBoundsAsync(dataOrigin, query)
                : await _gtfs.GetPositionsAsync(dataOrigin);
            return Ok(positions ?? Enumerable.Empty<KomIkaanVehiclePosition>());
        }


        [HttpGet("{dataOrigin}/alerts")]
        public async Task<ActionResult<IEnumerable<GTFSAlert>>> GetAlertsAsync(string dataOrigin, [FromQuery] int limit = 100, [FromQuery] int offset = 0)
        {
            _logger.LogInformation("Fetching alerts for dataOrigin: {DataOrigin}, limit: {Limit}, offset: {Offset}", dataOrigin, limit, offset);
            var alerts = await _gtfs.GetAlertsAsync(dataOrigin, limit, offset);
            return Ok(alerts ?? Enumerable.Empty<GTFSAlert>());
        }

        [HttpGet("{dataOrigin}/alerts/{alertId}")]
        public async Task<ActionResult<AlertDetails>> GetAlertDetailsAsync(string dataOrigin, string alertId)
        {
            _logger.LogInformation("Fetching alert details for {DataOrigin}/{AlertId}", dataOrigin, alertId);
            var details = await _gtfs.GetAlertDetailsAsync(dataOrigin, alertId);
            if (details == null)
            {
                return NotFound($"No alert '{alertId}' for feed '{dataOrigin}'.");
            }
            return Ok(details);
        }

        [HttpGet("delays/top")]
        public async Task<ActionResult<IEnumerable<TopDelayedStop>>> GetTopDelayedStopsAsync([FromQuery] int limit, [FromQuery] string? dataOrigin)
        {
            var safeLimit = limit <= 0 ? 25 : limit;
            _logger.LogInformation("Fetching top delayed stops. limit: {Limit}, dataOrigin: {DataOrigin}", safeLimit, dataOrigin);
            var topStops = await _gtfs.GetTopDelayedStopsAsync(safeLimit, dataOrigin);
            return Ok(topStops);
        }
    }
}
