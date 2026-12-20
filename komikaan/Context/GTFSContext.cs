using System.Data;
using System.Diagnostics;
using Dapper;
using komikaan.Data.API;
using komikaan.Data.GTFS;
using komikaan.Common.Enums;
using komikaan.Data.Models;
using komikaan.Infrastructure;
using komikaan.GTFS.Models.Static.Enums;
using komikaan.Handlers;
using komikaan.Interfaces;
using komikaan.Models;
using Npgsql;

using Shape = komikaan.GTFS.Models.Static.Models.Shape;

namespace komikaan.Context
{
    // Random code to mess around with GTFS data
    // Very inefficient and not-prod ready
    // Essentially brute forcing to have fun
    // Also dont write this stuff at 23:00 while drunk
    // I am not even joking
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "AV1500:Member or local function contains too many statements", Justification = "This entire class needs a refactor")]
    public class GTFSContext : IGTFSContext
    {
        private readonly ILogger<GTFSContext> _logger;

        private readonly NpgsqlDataSource _dataSource;
        private List<Feed> _allFeeds;
        private List<CoverageDataPoint> _coveragePoints;

        private static bool _typeHandlersRegistered;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0290:Use primary constructor", Justification = "This entire class needs a refactor")]
        public GTFSContext(ILogger<GTFSContext> logger, IConfiguration configuration)
        {
            if (!_typeHandlersRegistered)
            {
                SqlMapper.AddTypeHandler(new SqlDateOnlyTypeHandler());
                SqlMapper.AddTypeHandler(new SqlTimeOnlyTypeHandler());
                SqlMapper.AddTypeHandler(new DoubleArrayHandler());
                SqlMapper.AddTypeHandler(new TextEnumHandler<ImportStatus>());
                Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
                _typeHandlersRegistered = true;
            }

            _logger = logger;
            var connectionString = configuration.GetConnectionString("gtfs") ?? throw new InvalidOperationException("A GTFS postgres database connection should be defined!");

            var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
            _dataSource = dataSourceBuilder.Build();
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Started initial loading of data");
            _allFeeds = (await CacheFeedsAsync()).ToList();
            _coveragePoints = (await GetCoverageAsync()).ToList();
            _logger.LogInformation("Finished initial loading of data");
            await Task.CompletedTask;
        }

        public async Task LoadRelevantDataAsync(CancellationToken cancellationToken)
        {
            _allFeeds = (await CacheFeedsAsync()).ToList();
            _coveragePoints = (await GetCoverageAsync()).ToList();
        }

        public async Task<IEnumerable<GTFSSearchStop>> FindAsync(string text, CancellationToken cancellationToken)
        {
            await using var dbConnection = await _dataSource.OpenConnectionAsync(cancellationToken);

            var foundStops = await dbConnection.QueryAsync<GTFSSearchStop>(
                @"select * from search_stop(@search)",
                new { search = text.ToLowerInvariant() },
                commandType: CommandType.Text
            );

            foreach (var stop in foundStops)
            {
                FixCoordinates(stop);
            }
            return foundStops;
        }

        private static void FixCoordinates(GTFSSearchStop stop)
        {
            if (stop.Coordinates != null)
            {
                foreach (var item in stop.Coordinates)
                {
                    stop.AdjustedCoordinates.Add(new SimpleCoordinate() { Longitude = item[0], Latitude = item[1] });
                }
            }
        }

        public async Task<GTFSTrip?> GetTripAsync(Guid tripId)
        {
            await using var dbConnection = await _dataSource.OpenConnectionAsync();

            var trip = await dbConnection.QueryFirstOrDefaultAsync<GTFSTrip>(
            @"select *, target_stop as target_stop_name from get_trip_from_id(@tripid) LIMIT 1",
                new
                {
                    tripid = tripId
                },
                commandType: CommandType.Text
            );

            if (trip != null)
            {
                var foundStops = await dbConnection.QueryAsync<GTFSTripStop>(
                // NULL lets the database resolve the service day itself, in the feed's own
                // timezone. Passing "today" from here would be the API's date (UTC), and GTFS
                // service days are civic dates in agency_timezone - between midnight and 01:00
                // in Amsterdam that is a day behind, which marked every stop of every trip as
                // skipped.
                @"select *, pick_up as pickup_type, drop_off as drop_off_type from get_stop_times_for_trip(@tripid, NULL::date)",
                    new
                    {
                        tripid = tripId
                    },
                    commandType: CommandType.Text
                );

                foreach (var stop in foundStops)
                {
                    ApplyCancellationSemantics(stop);
                }
                trip.Stops = foundStops;
                var shapes = await dbConnection.QueryAsync<KomikaanShape>(
                @"select * from get_shapes_from_trip(@tripid)",
                    new
                    {
                        tripid = tripId
                    },
                    commandType: CommandType.Text
                );
                trip.Shapes = shapes;
            }

            return trip;
        }

        public async Task<GTFSStopData?> GetStopAsync(string dataOrigin, string stopId)
        {
            await using var dbConnection = await _dataSource.OpenConnectionAsync();

            var stopwatch = Stopwatch.StartNew();

            var stop = await dbConnection.QueryFirstOrDefaultAsync<GTFSStopData>(
                @"select * from get_exact_stop_from_id(@stopid, @data_origin) LIMIT 1",
                new
                {
                    stopid = stopId,
                    data_origin = dataOrigin
                },
                commandType: CommandType.Text
            );

            _logger.LogInformation("Retrieved basic stop {time}", stopwatch.Elapsed);

            if (stop == null)
                return null;
            var primaryStopId = stop.PrimaryStop.ToString();

            stop.MergedStops = await GetMergedStopsAsync(dbConnection, primaryStopId, stop.StopType);
            _logger.LogInformation("Retrieved merged stops {time}", stopwatch.Elapsed);

            stop.Departures = await GetDeparturesAsync(dbConnection, primaryStopId, stop.StopType);
            _logger.LogInformation("Retrieved departures {time}", stopwatch.Elapsed);

            stop.RelatedStops = await GetRelatedStopsAsync(dbConnection, primaryStopId, stop.StopType);
            _logger.LogInformation("Retrieved related stops {time}", stopwatch.Elapsed);

            stop.Routes = await GetStopRoutesAsync(dbConnection, primaryStopId, stop.StopType);
            _logger.LogInformation("Retrieved routes {time}", stopwatch.Elapsed);

            stop.RelatedStops = FilterRelatedStops(stop.RelatedStops);
            _logger.LogInformation("Fixed stops {time}", stopwatch.Elapsed);

            return stop;
        }

        public async Task<GTFSStopData?> GetStopAsync(string stopId, ExtendedRouteType routeType)
        {
            // get_stop_from_id looks up related_stops.primary_stop, so the id must be a uuid
            if (!Guid.TryParse(stopId, out var stopGuid))
            {
                _logger.LogWarning("GetStopAsync called with non-uuid stop id {stopId}", stopId);
                return null;
            }

            await using var dbConnection = await _dataSource.OpenConnectionAsync();
            var stopwatch = Stopwatch.StartNew();

            var stop = await dbConnection.QueryFirstOrDefaultAsync<GTFSStopData>(
                @"select * from get_stop_from_id(@stopid, @stop_type) LIMIT 1",
                new
                {
                    stopid = stopGuid,
                    stop_type = routeType
                },
                commandType: CommandType.Text
            );
            _logger.LogInformation("Retrieved basic stop {time}", stopwatch.Elapsed);

            if (stop == null)
                return null;

            // get_stop_from_id does not return a primary_stop column, so the requested
            // id (the related_stops.primary_stop uuid) is the primary stop
            if (stop.PrimaryStop == Guid.Empty)
                stop.PrimaryStop = stopGuid;

            var primaryStopId = stop.PrimaryStop.ToString();

            // The follow-up queries are independent; run them in parallel on separate
            // connections so page load is the slowest query, not the sum of all of them.
            var mergedStopsTask = WithConnectionAsync(connection => GetMergedStopsAsync(connection, primaryStopId, routeType));
            var departuresTask = WithConnectionAsync(connection => GetDeparturesAsync(connection, primaryStopId, routeType));
            var relatedStopsTask = WithConnectionAsync(connection => GetRelatedStopsAsync(connection, primaryStopId, routeType));
            var routesTask = WithConnectionAsync(connection => GetStopRoutesAsync(connection, primaryStopId, routeType));

            stop.MergedStops = await mergedStopsTask;
            _logger.LogInformation("Retrieved merged stops {time}", stopwatch.Elapsed);

            stop.Departures = await departuresTask;
            _logger.LogInformation("Retrieved departures {time}", stopwatch.Elapsed);

            stop.RelatedStops = await relatedStopsTask;
            _logger.LogInformation("Retrieved related stops {time}", stopwatch.Elapsed);

            stop.Routes = await routesTask;
            _logger.LogInformation("Retrieved routes {time}", stopwatch.Elapsed);

            stop.RelatedStops = FilterRelatedStops(stop.RelatedStops);
            _logger.LogInformation("Fixed stops {time}", stopwatch.Elapsed);

            return stop;
        }

        private async Task<T> WithConnectionAsync<T>(Func<NpgsqlConnection, Task<T>> query)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await query(connection);
        }


        private async Task<IEnumerable<GTFSStopData>> GetMergedStopsAsync(
            Npgsql.NpgsqlConnection dbConnection,
            string stopId,
            ExtendedRouteType routeType)
        {
            return await dbConnection.QueryAsync<GTFSStopData>(
                @"select * from get_stoplocations_from_id(@stopid, @stop_type)",
                new
                {
                    stopid = stopId,
                    stop_type = routeType
                },
                commandType: CommandType.Text
            );
        }

        private async Task<IEnumerable<GTFSStopTime>> GetDeparturesAsync(
            Npgsql.NpgsqlConnection dbConnection,
            string stopId,
            ExtendedRouteType routeType)
        {
            // TODO: take user timezone into account
            var rows = await dbConnection.QueryAsync<GTFSStopTime>(
                @"select * from get_stop_times_from_stop(@stop, @stop_type, @time)",
                new
                {
                    stop = stopId,
                    stop_type = routeType,
                    time = DateTimeOffset.UtcNow.AddMinutes(-2)
                },
                commandType: CommandType.Text
            );

            // Large stations have many related platform stops, and feeds can contain the same
            // physical departure as several trips: one per platform, or once per overlapping
            // service pattern with slightly different times. Cluster rows by displayed identity
            // (origin + route + trip number, or origin + route + destination for bus stops,
            // whose trips have no number) within a five-minute chain and keep one row per
            // cluster, preferring the row that carries realtime data. Result is re-sorted by
            // departure time.
            var deduplicated = DeduplicateDepartures(rows, routeType).ToList();
            var departures = new List<GTFSStopTime>(deduplicated.Count);
            foreach (var row in deduplicated)
            {
                ApplyCancellationSemantics(row);
                // A stop whose realtime time is pushed 24h out while the trip itself is not
                // canceled does not happen at this stop (feeds use +24h instead of
                // schedule_relationship = SKIPPED). Don't list it as a departure here.
                if (!row.Canceled && string.Equals(row.StopScheduleRelationship, "SKIPPED", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                departures.Add(row);
            }

            return departures.OrderBy(DepartureTimeOf);
        }

        // Some feeds (e.g. NS via OpenOV) do not flag canceled trips with
        // schedule_relationship = CANCELED; instead they push the realtime stop times
        // exactly 24 hours into the future. Treat that convention as canceled too, and
        // drop the phantom "actual" times so the row sorts and displays on its planned
        // time instead of a day late.
        private static readonly TimeSpan CanceledByConventionThreshold = TimeSpan.FromHours(24);

        private static bool IsCanceledByRelationship(string? tripRelationship, string? stopRelationship)
        {
            return string.Equals(tripRelationship, "CANCELED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(stopRelationship, "CANCELED", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsCanceledByTimeConvention(DateTimeOffset? planned, DateTimeOffset? actual)
        {
            return planned is not null
                && actual is not null
                && actual - planned >= CanceledByConventionThreshold;
        }

        private static void ApplyCancellationSemantics(GTFSStopTime row)
        {
            // A trip/stop-level schedule relationship only comes from a realtime feed, so
            // its presence means the row carries realtime info (e.g. trip-level CANCELED
            // with no stop-level updates) — count it as realtime so it wins dedup.
            if (!string.IsNullOrEmpty(row.TripScheduleRelationship) || !string.IsNullOrEmpty(row.StopScheduleRelationship))
            {
                row.RealTime = true;
            }

            var info = ClassifyCancellation(new RealtimeStopTimes
            {
                TripRelationship = row.TripScheduleRelationship,
                StopRelationship = row.StopScheduleRelationship,
                PlannedDeparture = row.PlannedDepartureTime,
                ActualDeparture = row.ActualDepartureTime,
                PlannedArrival = row.PlannedArrivalTime,
                ActualArrival = row.ActualArrivalTime,
            });

            row.Canceled = info.Canceled;
            if (info.StopSkipped)
            {
                row.StopScheduleRelationship = "SKIPPED";
            }

            if (info.Canceled || info.StopSkipped)
            {
                row.ActualArrivalTime = null;
                row.ActualDepartureTime = null;
            }
        }

        private static void ApplyCancellationSemantics(GTFSTripStop stop)
        {
            if (!string.IsNullOrEmpty(stop.TripScheduleRelationship) || !string.IsNullOrEmpty(stop.StopScheduleRelationship))
            {
                // GTFSTripStop.RealTime is not part of this model; nothing to set.
            }

            var info = ClassifyCancellation(new RealtimeStopTimes
            {
                TripRelationship = stop.TripScheduleRelationship,
                StopRelationship = stop.StopScheduleRelationship,
                PlannedDeparture = stop.PlannedDepartureTime,
                ActualDeparture = stop.ActualDepartureTime,
                PlannedArrival = stop.PlannedArrivalTime,
                ActualArrival = stop.ActualArrivalTime,
            });

            stop.Canceled = info.Canceled;
            if (info.StopSkipped)
            {
                stop.StopScheduleRelationship = "SKIPPED";
            }

            if (info.Canceled || info.StopSkipped)
            {
                stop.ActualArrivalTime = null;
                stop.ActualDepartureTime = null;
            }
        }

        private sealed class RealtimeStopTimes
        {
            public string? TripRelationship { get; init; }
            public string? StopRelationship { get; init; }
            public DateTimeOffset? PlannedDeparture { get; init; }
            public DateTimeOffset? ActualDeparture { get; init; }
            public DateTimeOffset? PlannedArrival { get; init; }
            public DateTimeOffset? ActualArrival { get; init; }
        }

        private readonly record struct CancellationInfo(bool Canceled, bool StopSkipped);

        // +24h on a stop while the trip is not canceled = the train does not call at
        // this stop (skipped), not that the trip is canceled.
        private static CancellationInfo ClassifyCancellation(RealtimeStopTimes times)
        {
            var canceled = IsCanceledByRelationship(times.TripRelationship, times.StopRelationship);
            var stopSkipped = !canceled
                && (IsCanceledByTimeConvention(times.PlannedDeparture, times.ActualDeparture)
                    || IsCanceledByTimeConvention(times.PlannedArrival, times.ActualArrival));
            return new CancellationInfo(canceled, stopSkipped);
        }

        private static IEnumerable<GTFSStopTime> DeduplicateDepartures(IEnumerable<GTFSStopTime> rows, ExtendedRouteType routeType)
        {
            return rows
                // Train numbers are unique per day, so a numbered row merges across data
                // origins (the same physical train often appears in several feeds, e.g.
                // OpenOV and eurostar), across platforms of the merged station, and across
                // slightly different times — one row per train number.
                // Unnumbered rows (bus/metro/tram) still cluster per origin + route within
                // a five-minute chain, since those legitimately repeat every few minutes.
                .GroupBy(departure => !string.IsNullOrEmpty(departure.Shortname)
                    ? "nr:" + departure.Shortname
                    : departure.DataOrigin + "|" + departure.RouteShortName + "|" + ClusterKeyOf(departure, routeType))
                .SelectMany(group => group.Key.StartsWith("nr:", StringComparison.Ordinal)
                    ? new[] { PickPreferredRow(group) }
                    : ClusterByDepartureTime(group).Select(PickPreferredRow));
        }

        private static string ClusterKeyOf(GTFSStopTime departure, ExtendedRouteType routeType)
        {
            // Train numbers are unique per day. Bus trips have no number, so cluster those by
            // destination instead (same line + destination within minutes = same departure).
            // Other unnumbered modes (metro/tram run every 2-3 minutes legitimately) fall back
            // to the exact departure time.
            if (!string.IsNullOrEmpty(departure.Shortname))
            {
                return "nr:" + departure.Shortname;
            }

            var typeValue = (int)routeType;
            if (typeValue == 3 || (typeValue >= 700 && typeValue <= 716))
            {
                return "dest:" + departure.Headsign;
            }

            return "t:" + DepartureTimeOf(departure);
        }

        private static IEnumerable<IEnumerable<GTFSStopTime>> ClusterByDepartureTime(IEnumerable<GTFSStopTime> rows)
        {
            var maxGap = TimeSpan.FromMinutes(5);
            var clusters = new List<List<GTFSStopTime>>();
            foreach (var row in rows.OrderBy(DepartureTimeOf))
            {
                var rowTime = DepartureTimeOf(row);
                var previousTime = clusters.Count > 0 ? DepartureTimeOf(clusters[^1][^1]) : null;
                // Numbered rows merge within five minutes inclusive; unnumbered rows only
                // below five minutes, so a legitimate exact-five-minute headway is kept.
                var withinGap = string.IsNullOrEmpty(row.Shortname)
                    ? previousTime is not null && rowTime is not null && rowTime.Value - previousTime.Value < maxGap
                    : previousTime is not null && rowTime is not null && rowTime.Value - previousTime.Value <= maxGap;
                if (withinGap)
                {
                    clusters[^1].Add(row);
                }
                else
                {
                    clusters.Add(new List<GTFSStopTime> { row });
                }
            }

            return clusters;
        }

        private static GTFSStopTime PickPreferredRow(IEnumerable<GTFSStopTime> rows)
        {
            return rows
                .OrderByDescending(row => row.RealTime == true)
                // When feeds disagree about the same train (e.g. eurostar says CANCELED,
                // OpenOV still says Scheduled), prefer the canceled copy so a canceled
                // train is never shown as running.
                .ThenByDescending(row => string.Equals(row.TripScheduleRelationship, "CANCELED", StringComparison.OrdinalIgnoreCase))
                .ThenBy(DepartureTimeOf)
                .ThenBy(row => row.PlannedPlatform, StringComparer.Ordinal)
                .First();
        }

        private static DateTimeOffset? DepartureTimeOf(GTFSStopTime departure)
        {
            return departure.PlannedDepartureTime ?? departure.DepartureTime ?? departure.ArrivalTime;
        }

        private async Task<IEnumerable<GTFSStopData>> GetRelatedStopsAsync(
            Npgsql.NpgsqlConnection dbConnection,
            string stopId,
            ExtendedRouteType routeType)
        {
            return await dbConnection.QueryAsync<GTFSStopData>(
                @"select * from get_related_stops(@stop, @stop_type)",
                new
                {
                    stop = stopId,
                    stop_type = routeType
                },
                commandType: CommandType.Text
            );
        }

        private async Task<IEnumerable<GTFSRoute>> GetStopRoutesAsync(Npgsql.NpgsqlConnection dbConnection, string stopId, ExtendedRouteType routeType)
        {
            return await dbConnection.QueryAsync<GTFSRoute>(
                @"select * from get_routes_from_stop(@stop, @stop_type)",
                new
                {
                    stop = stopId,
                    stop_type = routeType
                },
                commandType: CommandType.Text
            );
        }

        private static IEnumerable<GTFSStopData> FilterRelatedStops(IEnumerable<GTFSStopData> relatedStops)
        {
            var keptStations = new List<GTFSStopData>();

            foreach (var relatedStop in relatedStops)
            {
                var existing = keptStations.FirstOrDefault(stops => stops.StopType == relatedStop.StopType);

                if (existing == null)
                {
                    keptStations.Add(relatedStop);
                    continue;
                }

                if (!string.IsNullOrEmpty(relatedStop.ParentStation) &&
                    string.IsNullOrEmpty(existing.ParentStation))
                {
                    keptStations.Remove(existing);
                    keptStations.Add(relatedStop);
                }
            }

            return keptStations;
        }


        public async Task<IEnumerable<GTFSSearchStop>> GetNearbyStopsAsync(double longitude, double latitude, CancellationToken cancellationToken)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var foundStops = await connection.QueryAsync<GTFSSearchStop>(
            @"select * from nearby_stops(@longitude, @latitude)",
                new { longitude = longitude, latitude = latitude },
                commandType: CommandType.Text
            );

            foreach (var stop in foundStops)
            {
                FixCoordinates(stop);
            }
            return foundStops;
        }

        private async Task<IEnumerable<Feed>> CacheFeedsAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var data = await connection.QueryAsync<Feed>(
            @"select * from get_all_feeds()",
                commandType: CommandType.Text
            );

            // Older clients only render `state`, and the harvester no longer writes its progress
            // text there, so fold the lifecycle back into it for them. Presentation logic, so it
            // stays here rather than on the DTO.
            foreach (var feed in data)
            {
                feed.State = LegacyState(feed);
            }

            return data;
        }

        /// <summary>
        /// The legacy <c>state</c> string, derived from the lifecycle for clients that predate it.
        /// </summary>
        private static string LegacyState(Feed feed)
        {
            return feed.ImportStatus switch
            {
                ImportStatus.Running => string.IsNullOrWhiteSpace(feed.CurrentActivity)
                    ? "Importing"
                    : feed.CurrentActivity!,
                ImportStatus.Queued => "Import pending",
                ImportStatus.Succeeded => "Success",
                ImportStatus.Failed => feed.LastFailureReason ?? "FAILED",
                _ => feed.State ?? "unknown"
            };
        }

        public Task<IEnumerable<Feed>> GetFeedsAsync()
        {
            return Task.FromResult(_allFeeds.AsEnumerable());
        }

        public async Task<IEnumerable<string>> GetFeedNamesAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<string>(
                @"SELECT * FROM public.get_all_feed_names()",
                commandType: CommandType.Text
            );
        }

        public async Task<IEnumerable<string>> GetRealtimeFeedNamesAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<string>(
                @"SELECT DISTINCT supplier_configuration_name FROM public.realtime_configurations WHERE enabled = true ORDER BY supplier_configuration_name",
                commandType: CommandType.Text
            );
        }

        /// <summary>
        /// Timestamps only, straight off <c>supplier_configurations</c>. Deliberately not
        /// <c>get_all_feeds()</c>: that one counts stops, routes, trips and vehicles per supplier
        /// and takes half a minute, which is fine once at startup and wrong for a scrape every
        /// fifteen seconds.
        /// </summary>
        public async Task<IEnumerable<FeedFreshness>> GetFeedFreshnessAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<FeedFreshness>(
                @"SELECT name, import_status, active_import_id, current_activity,
                         import_requested_at, import_started_at,
                         last_success_at, last_failure_at, last_failure_reason,
                         last_polled_at, last_poll_failed_at, last_poll_error,
                         polling_rate, download_pending, last_checked, state,
                         last_import_start, last_import_success
                  FROM public.supplier_configurations
                  ORDER BY name",
                commandType: CommandType.Text
            );
        }

        public async Task<IEnumerable<GTFSRoute>?> GetDataOriginRoutesAsync(string dataOrigin)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<GTFSRoute>(
            @"select * from get_routes_from_data_origin(@dataorigin)",
                new { dataorigin = dataOrigin },
                commandType: CommandType.Text
            );
        }

        public async Task<GTFSRouteDetails?> GetRouteAsync(string dataOrigin, string routeId)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var route = await connection.QueryFirstOrDefaultAsync<GTFSRouteDetails>(
                @"select * from get_route_from_id(@dataorigin, @routeid) LIMIT 1",
                new { dataorigin = dataOrigin, routeid = routeId },
                commandType: CommandType.Text
            );

            if (route == null) return null;

            var stops = await connection.QueryAsync<GTFSSearchStop>(
                @"select * from get_stops_from_route(@dataorigin, @routeid)",
                new { dataorigin = dataOrigin, routeid = routeId },
                commandType: CommandType.Text
            );
            foreach (var stop in stops)
            {
                FixCoordinates(stop);
            }

            var shapes = await connection.QueryAsync<KomikaanShape>(
                @"select * from get_shapes_from_route(@dataorigin, @routeid)",
                new { dataorigin = dataOrigin, routeid = routeId },
                commandType: CommandType.Text
            );

            var dateRange = await connection.QueryFirstOrDefaultAsync<GTFSRouteServiceDateRange>(
                @"select * from get_service_date_range_from_route(@dataorigin, @routeid) LIMIT 1",
                new { dataorigin = dataOrigin, routeid = routeId },
                commandType: CommandType.Text
            ).ConfigureAwait(true);

            route.Shapes = shapes;
            route.Stops = stops;
            route.FirstRun = dateRange?.FirstRun;
            route.LastRun = dateRange?.LastRun;

            var timetable = await connection.QueryAsync<GTFSRouteTimetableRow>(
                @"select * from get_timetable_from_route(@dataorigin, @routeid, @target_date)",
                new { dataorigin = dataOrigin, routeid = routeId, target_date = DateOnly.FromDateTime(DateTime.Today) },
                commandType: CommandType.Text
            );
            route.Timetable = timetable;

            return route;
        }

        public async Task<IEnumerable<GTFSRouteTimetableRow>> GetTimetableAsync(string dataOrigin, string routeId, DateOnly? date)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<GTFSRouteTimetableRow>(
                @"select * from get_timetable_from_route(@dataorigin, @routeid, @target_date)",
                new { dataorigin = dataOrigin, routeid = routeId, target_date = date },
                commandType: CommandType.Text
            );
        }

        public async Task<IEnumerable<DatabaseAgency>?> GetAgenciesAsync(string dataOrigin)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var data = await connection.QueryAsync<DatabaseAgency>(
            @"select * from get_agencies_from_data_origin(@dataorigin)",
                new { dataorigin = dataOrigin },
                commandType: CommandType.Text
            );

            return data;
        }

        public async Task<IEnumerable<Shape>?> GetShapesAsync(string dataOrigin)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var data = await connection.QueryAsync<Shape>(
            @"select id as shape_id, latitude as shape_pt_lat, longitude as shape_pt_lon from get_shapes_from_data_origin(@dataorigin)",
                new { dataorigin = dataOrigin },
                commandType: CommandType.Text
            );

            return data;
        }

        public async Task<IEnumerable<GTFSSearchStop>?> GetStopsAsync(string dataOrigin)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var data = await connection.QueryAsync<GTFSSearchStop>(
            @"select * from get_stops_from_data_origin(@dataorigin)",
                new { dataorigin = dataOrigin },
                commandType: CommandType.Text
            );

            foreach (var stop in data)
            {
                FixCoordinates(stop);
            }

            return data;
        }

        public async Task<IEnumerable<TrainStationPerformance>> GetTrainStationPerformanceAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            // get_train_station_performance() returns stop_type as the text 'Train', which does not
            // map to the int property; the in-bounds variant returns the real integer stop_type.
            // Use it with world-wide bounds so all stations are returned.
            return await connection.QueryAsync<TrainStationPerformance>(
                @"SELECT * FROM public.get_train_station_performance_in_bounds(-90, 90, -180, 180, @limit)",
                new { limit = 100000 },
                commandType: CommandType.Text
            );
        }

        public async Task<IEnumerable<TrainStationPerformance>> GetTrainStationPerformanceInBoundsAsync(TrainStationViewportQuery query)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var normalizedLimit = Math.Clamp(query.Limit, 1, 3000);

            return await connection.QueryAsync<TrainStationPerformance>(
                @"SELECT * FROM public.get_train_station_performance_in_bounds(@minLat, @maxLat, @minLon, @maxLon, @limit)",
                new
                {
                    minLat = query.MinLatitude,
                    maxLat = query.MaxLatitude,
                    minLon = query.MinLongitude,
                    maxLon = query.MaxLongitude,
                    limit = normalizedLimit
                },
                null,
                30,
                CommandType.Text
            );
        }

        public async Task<MapViewportData> GetMapViewportDataAsync(MapViewportQuery query)
        {
            var normalizedShapeLimit = Math.Clamp(query.ShapeLimit, 5, 3000);
            var normalizedStopLimit = Math.Clamp(query.StopLimit, 0, 20000);
            var normalizedZoom = Math.Clamp(query.Zoom, 1, 20);

            // Run shapes and stops queries in parallel — each needs its own connection.
            var shapesTask = FetchShapesAsync(query, normalizedShapeLimit, normalizedZoom);
            var stopsTask = FetchStopsAsync(query, normalizedStopLimit);

            var shapes = await shapesTask;
            var stops = (await stopsTask).ToList();
            foreach (var stop in stops)
            {
                FixCoordinates(stop);
            }

            return new MapViewportData
            {
                Shapes = shapes,
                Stops = stops
            };
        }

        private async Task<IEnumerable<MapShapePoint>> FetchShapesAsync(MapViewportQuery query, int shapeLimit, int zoom)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<MapShapePoint>(
                @"SELECT * FROM public.get_map_shapes_in_bounds(@minLat, @maxLat, @minLon, @maxLon, @shapeLimit, @zoom, @fullShapes)",
                new
                {
                    minLat = query.MinLatitude,
                    maxLat = query.MaxLatitude,
                    minLon = query.MinLongitude,
                    maxLon = query.MaxLongitude,
                    shapeLimit,
                    zoom,
                    fullShapes = query.FullShapes
                },
                null,
                30,
                CommandType.Text
            );
        }

        private async Task<IEnumerable<GTFSSearchStop>> FetchStopsAsync(MapViewportQuery query, int stopLimit)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<GTFSSearchStop>(
                @"SELECT * FROM public.get_map_stops_in_bounds(@minLat, @maxLat, @minLon, @maxLon, @stopLimit)",
                new
                {
                    minLat = query.MinLatitude,
                    maxLat = query.MaxLatitude,
                    minLon = query.MinLongitude,
                    maxLon = query.MaxLongitude,
                    stopLimit
                },
                null,
                30,
                CommandType.Text
            );
        }

        public async Task<IEnumerable<GTFSRoute>> GetRoutesNearPointAsync(double latitude, double longitude, double bboxDegrees)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var routes = await connection.QueryAsync<GTFSRoute>(
                @"SELECT * FROM public.get_routes_near_point(@lat, @lon, @bbox)",
                new { lat = latitude, lon = longitude, bbox = bboxDegrees },
                null,
                30,
                CommandType.Text
            );
            return routes;
        }

        public async Task<IEnumerable<GTFSRoute>> GetRoutesByShapeAsync(string dataOrigin, string shapeId)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var routes = await connection.QueryAsync<GTFSRoute>(
                @"SELECT * FROM public.get_routes_from_shape(@dataOrigin, @shapeId)",
                new { dataOrigin, shapeId },
                null,
                30,
                CommandType.Text
            );
            return routes;
        }

        public async Task<IEnumerable<KomIkaanVehiclePosition>?> GetPositionsAsync(string dataOrigin)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var data = await connection.QueryAsync<KomIkaanVehiclePosition>(
            @"select * from get_positions_from_data_origin(@dataorigin)",
                new { dataorigin = dataOrigin },
                commandType: CommandType.Text
            );

            return data;
        }

        public async Task<IEnumerable<GTFSSearchStop>?> GetStopsInBoundsAsync(string dataOrigin, FeedViewportQuery query)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var data = await connection.QueryAsync<GTFSSearchStop>(
            @"select * from get_stops_from_data_origin_in_bounds(@dataorigin, @minlat, @maxlat, @minlon, @maxlon, @limit)",
                new { dataorigin = dataOrigin, minlat = query.MinLatitude, maxlat = query.MaxLatitude, minlon = query.MinLongitude, maxlon = query.MaxLongitude, limit = query.Limit },
                commandType: CommandType.Text
            );

            foreach (var stop in data)
            {
                FixCoordinates(stop);
            }

            return data;
        }

        public async Task<IEnumerable<KomIkaanVehiclePosition>?> GetPositionsInBoundsAsync(string dataOrigin, FeedViewportQuery query)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            return await connection.QueryAsync<KomIkaanVehiclePosition>(
            @"select * from get_positions_from_data_origin_in_bounds(@dataorigin, @minlat, @maxlat, @minlon, @maxlon, @limit)",
                new { dataorigin = dataOrigin, minlat = query.MinLatitude, maxlat = query.MaxLatitude, minlon = query.MinLongitude, maxlon = query.MaxLongitude, limit = query.Limit },
                commandType: CommandType.Text
            );
        }

        async Task<IEnumerable<KomIkaanVehiclePosition>> IGTFSContext.GetNearbyVehiclesAsync(double longitude, double latitude, CancellationToken cancellationToken)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var vehicles = await connection.QueryAsync<KomIkaanVehiclePosition>(
            @"select * from nearby_vehicles(@longitude, @latitude, @distance)",
                new { longitude = longitude, latitude = latitude, distance = 800 },
                commandType: CommandType.Text
            );

            return vehicles;
        }

        public async Task<IEnumerable<GTFSAlert>?> GetAlertsAsync(string dataOrigin, int limit, int offset)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var alerts = await connection.QueryAsync<GTFSAlert>(
                "SELECT * FROM public.get_alerts_from_data_origin(@dataOriginParam, @limitParam, @offsetParam)",
                new { dataOriginParam = dataOrigin, limitParam = limit, offsetParam = offset },
                commandType: CommandType.Text
            );

            return alerts;
        }

        public async Task<IEnumerable<GTFSAlert>?> GetAlertsForStopAsync(Guid stopId, ExtendedRouteType stopType)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var alerts = await connection.QueryAsync<GTFSAlert>(
                "SELECT * FROM public.get_alerts_from_stop(@stop_id, @stop_type)",
                new
                {
                    stop_id = stopId,
                    stop_type = stopType
                },
                commandType: CommandType.Text
            );

            return alerts;
        }

        public async Task<AlertDetails?> GetAlertDetailsAsync(string dataOrigin, string alertId)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();

            var alert = await connection.QueryFirstOrDefaultAsync<GTFSAlert>(
                "SELECT * FROM public.get_alert_details(@dataOrigin, @alertId)",
                new { dataOrigin, alertId },
                commandType: CommandType.Text
            );
            if (alert == null)
            {
                return null;
            }

            var periods = await connection.QueryAsync<AlertActivePeriod>(
                "SELECT * FROM public.get_alert_active_periods(@dataOrigin, @alertId)",
                new { dataOrigin, alertId },
                commandType: CommandType.Text
            );
            var entities = await connection.QueryAsync<AlertEntityInfo>(
                "SELECT * FROM public.get_alert_entities(@dataOrigin, @alertId)",
                new { dataOrigin, alertId },
                commandType: CommandType.Text
            );
            var history = await connection.QueryAsync<AlertHistoryEntry>(
                "SELECT * FROM public.get_alert_history(@dataOrigin, @alertId, 200)",
                new { dataOrigin, alertId },
                commandType: CommandType.Text
            );
            var mapShapes = await connection.QueryAsync<AlertMapPoint>(
                "SELECT * FROM public.get_alert_map_shapes(@dataOrigin, @alertId, 20000)",
                new { dataOrigin, alertId },
                commandType: CommandType.Text
            );

            return new AlertDetails
            {
                Alert = alert,
                Periods = periods,
                Entities = entities,
                History = history,
                MapShapes = mapShapes,
            };
        }

        public async Task<IEnumerable<TopDelayedStop>> GetTopDelayedStopsAsync(int limit, string? dataOrigin)
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var normalizedLimit = Math.Clamp(limit, 1, 100);

            var delayedStops = await connection.QueryAsync<TopDelayedStop>(
                @"SELECT *
                  FROM (SELECT * FROM public.get_top_delayed_stops()) f
                  WHERE (@dataorigin IS NULL OR f.data_origin = @dataorigin)
                  ORDER BY (f.delay_count + f.cancellation_count) DESC, f.average_delay DESC NULLS LAST
                  LIMIT @limit",
                new { dataorigin = dataOrigin, limit = normalizedLimit },
                commandType: CommandType.Text
            );

            return delayedStops;
        }

        public IEnumerable<CoverageDataPoint>? GetCoverage()
        {
            return _coveragePoints;
        }

        private async Task<IEnumerable<CoverageDataPoint>> GetCoverageAsync()
        {
            await using var connection = await _dataSource.OpenConnectionAsync();
            var data = await connection.QueryAsync<CoverageDataPoint>(
                "SELECT * FROM public.api_get_coverage_from_feeds()",
                commandType: CommandType.Text, commandTimeout: 90
            );

            return data;
        }
    }
}

