# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

[2.29.0] - 29-11-2026
### Added
- Search results (`GET /v1/stops/search`) and stop details (`GET /v1/stops/{stopId}/{stopType}`) now include `place`, `province` and `country` (ISO 3166-1 alpha-3), derived from the stop coordinates via `get_place_info`: NL gemeente + provincie from `nl_gemeenten`, worldwide municipality/province/country from GADM 4.1 — so the UI can show a flag emoji and "place, province" under each stop
- `GET /v1/feeds/{dataOrigin}/alerts/{alertId}` returning alert details (alert, active periods, entities, history, affected shapes with route colors)
- `MapShapePoint` extended with route color/short_name/type for the network map
### Fixed
- Top-delayed stops ordering wrapped in a subquery (Postgres mis-sorts DESC NULLS LAST directly on a function scan)

[2.28.0] - 28-11-2026
### Changed
- Dependency updates: Dapper 2.1.89 -> 2.1.100, Npgsql 10.0.3 -> 11.0.0, Serilog.AspNetCore 10.0.0 -> 11.0.0, komikaan.GTFS 4.4.1 -> 4.5.0, coverlet.collector 10.1.0 -> 10.1.1

[2.27.0] - 15-11-2026
### Added
- Timetable rows (`/v1/routes/{dataOrigin}/{routeId}/timetable`) now include `directionId` (from `trips.direction`) so the UI can show one direction at a time instead of mixing both

[2.26.0] - 15-11-2026
### Added
- `GET /v1/feeds/{dataOrigin}/stops` and `/positions` accept optional `minLatitude`/`maxLatitude`/`minLongitude`/`maxLongitude`/`limit` query params; when a bbox is given, only entities inside it (hard-capped) are returned via new `get_stops_from_data_origin_in_bounds` / `get_positions_from_data_origin_in_bounds` functions. Without a bbox the endpoints behave as before

[2.25.0] - 15-11-2026
### Added
- Vehicle position responses (`/v1/feeds/{dataOrigin}/positions`, nearby vehicles) now include the GTFS-RT VehicleDescriptor fields: `vehicleId`, `vehicleLabel`, `vehicleLicensePlate` (null when the feed does not report them)

[2.24.3] - 15-11-2026
### Fixed
- `GET /v1/stops/{stopId}/{stopType}` (and its `/alerts` variant) now convert classic numeric stop types (0-12) to their extended equivalent (e.g. `0` -> `TramService`/900) before querying, so old numeric links keep resolving now that `stops.stop_type` only holds extended values; previously the lookup missed and `stopType` was serialized as a bare number, which crashed the webapp (`stopType.includes is not a function`)

[2.24.2] - 14-11-2026
### Fixed
- `GET /v1/stops/{stopId}/{stopType}` is much faster: the follow-up queries (merged stops, departures, related stops, routes) now run in parallel on separate connections instead of sequentially
- Bus-stop departures are clustered by line + destination (bus trips have no train number); other unnumbered modes keep exact-time dedup so legitimate 2-3 minute metro/tram headways are preserved
- `GET /v1/stops/{stopId}/{stopType}` now returns a populated `primaryStop` (the requested uuid); `get_stop_from_id` has no `primary_stop` column, so it previously came back as the zero GUID and the webapp requested alerts for `00000000-0000-0000-0000-000000000000`

- Departures no longer show the same physical departure twice/thrice and are returned time-ordered again: rows are clustered within a five-minute chain by displayed identity (train number when present, otherwise line + destination) because the OpenOV feed repeats one physical departure per overlapping service pattern with slightly different times/platforms (e.g. IC 1577 at Amsterdam Centraal on 2026-11-15 at 20:59 on 15b and 21:00 on 10b; bus 42 at Prins Hendrikkade twice 39s apart; bus 314 twice 4 min apart); the row with realtime data is preferred. Verified against the NS reisinformatie API at Amsterdam Centraal

[2.24.1] - 14-11-2026
### Fixed
- `GET /v1/stops/{stopId}/{stopType}` (and its `/alerts` variant) now accept numeric stop types 0-12 (e.g. `/stops/<uuid>/1`) in addition to `ExtendedRouteType` names like `RailwayService`/`BusService`; previously these returned `400 The value '1' is invalid`. Unparseable values now return `422` with a clear message

[2.24.0] - 14-11-2026
### Fixed
- `GET /v1/stops/{stopId}/{stopType}` returned a 500 for non-uuid stop ids; it now returns 404 (the id must be a primary-stop uuid, as the database functions require)
- `GET /v1/stops/train-stations` crashed parsing `stop_type` (`'Train'` text vs `int`); now uses the bounds variant of the database function with world-wide bounds
- Trip endpoint now maps `target_stop` to `TargetStopName` and `pick_up`/`drop_off` to `PickupType`/`DropOffType` of trip stops
- `GET /v1/feeds/{dataOrigin}/shapes` now returns populated `shapeId`/`shapePtLat`/`shapePtLon` instead of empty values
- `KomIkaanVehiclePosition.MeasurementTime` is now nullable, matching the nullable database column
- Removed `Feed.LastFailure` (no matching column in `get_all_feeds()`)

### Changed
- GTFS data classes moved from the `komikaan.Context` namespace to `komikaan.Data.GTFS`
- `GTFSContext` now uses a pooled `NpgsqlDataSource` instead of a new connection per query, and registers Dapper type handlers only once
- Removed unused code: `TripTimeInfo`, `PaginatedResponse`, `HttpLoggingHandler`, disruption/leg enums
- `DataService` reload interval is configurable via `DataService:ReloadIntervalMinutes`
- Controllers consistently return `ActionResult` with proper 404/422 responses; map endpoints validate viewport bounds and coordinates

[2.23.0] - 14-11-2026
### Changed
- Update to .NET 10 SDK 10.0.400 and bump all NuGet dependencies to their latest versions

[2.22.0] - 23-08-2026
### Changed
- Bump dependencies

[2.21.1] - 23-08-2026
### Changed
- Dependency update in 2.20.0 caused DateOnly and TimeOnly objects to break

[2.21.0] - 23-08-2026
### Added
- /feeds/names
- /feeds/realtime-names
- /feeds/delays/top
- /stops/train-stations
- Map controller features to allow more specific exploring

[2.20.0] - 21-03-2026
### Changed
- Update to .NET 10

[2.19.0] - 21-03-2026
### Added
- Route details endpoint with shapes, merged stops, timetable rows, and service date range metadata
- Route timetable endpoint with date filtering and `404` for dates with no trips
- Per-stop trip timezone data so trip times can be rendered in each stop's local timezone
### Changed
- Route stop ordering now follows a canonical trip sequence instead of unstable grouping order
- Route details now default timetable loading to the current day
- `DataService` startup is configurable through `DataService.StartSuppliers`
### Fixed
- Route lookup supports route id and short name consistently across SQL and API calls
- Timetable calendar exception matching now uses textual `added` / `removed` values case-insensitively

[2.18.0] - 09-03-2026
### Added
- Pagination support for alerts endpoint with `limit` and `offset` query parameters

[2.17.1] - 18-01-2025
### Changed
- Start and end times for alerts
- Update komikaan.GTFS 4.2.0 > 4.4.1

[2.17.0] - 11-01-2025
### Added
- feeds/coverage endpoint showing coverage
### Changed
- Some renaming of models

[2.16.2] - 07-01-2025
### Added
- Split up ScheduleRelationShips into StopScheduleRelationship and TripScheduleRelationship
### Removed
- Remove legacy NS API models

[2.16.1] - 06-01-2025
### Added
- Support retrieving StartFrom, StartsBefore, EndsAt

[2.16.0] - 04-01-2025
### Added
- Get alerts from a stop

[2.15.0] - 28-12-2025
### Added
- Load credits data into Feeds

[2.14.0] - 28-12-2025
### Added
- Added /exact/{dataOrigin}/{stopId} allowing for searching for specific stops
### Changed
- Code cleanup

[2.13.0] - 17-12-2025
### Changed
- StopId from Guid to String

[2.12.0] - 17-08-2025
### Changed
- RouteType > ExtendedRouteType

[2.10.1] - 25-05-2025
### Added
- Alert data is passed through
### Changed
- /trips passes enroute data

[2.10.0] - 04-05-2025
### Changed
- NearbyStops now also provides vehicle data

[2.9.0] - 29-03-2025
### Added
- Stop details now returns more mergedstops info
### Changed
- Package updates

[2.8.6] - 13-01-2025
### Changed
- Fix switched around NearbyStops coordinates

[2.8.5] - 05-01-2025
### Added
- Realtime bool to Feed object
- StopTimes int to Feed object

[2.8.4] - 27-12-2024
### Added
- Removed legacy Refit + NS code

[2.8.3] - 27-12-2024
### Changed
- Properly use the NPGSql datasource builder

[2.8.2] - 10-10-2024
- Log lines for stop retrieval

[2.8.1] - 10-10-2024
- Fix platform codes not showing

[2.8.0] - 10-09-2024
- Realtime related changes

[2.7.1] - 25-08-2024
### Added
- Feeds controller
- Cached feeds
### Removed
- Cached all stops

[2.6.0] - 04-08-2024
### Added
-- When collecting stops, also collect routes

[2.4.0] - 04-08-2024
### Added
- Get nearby stops from coordinates
### Removed
- Remove SimpleStops and replace the with GTFSStops

[2.1.1] - 29-07-2024
### Added
- List amount of merged stops for a stop

[2.1.0] - 29-07-2024
### Changed
- Adjust stop time retrieval, pass a datetimeoffset and give a time thats 2 minutes old

[2.0.0] - 13-07-2024
### Added
- GTFS support from multiple sources/countries
### Changed
- lowercase for controller paths
### Removed
- Travel advice related items

[1.7.5] - 24-04-2024
### Changed
- Make sure disruptions are properly detected
- Adapt unit tests to test for these disruptions

[1.7.4] - 24-04-2024
### Changed
- Use DisruptionType Disruption instead of Calamity

[1.7.3] - 24-04-2024
### Changed
- Fix maybe state

[1.7.2] - 24-04-2024
### Changed
- Prevent data retrieval timer from failing due to external API's timing out
- Take in account calamity when calculating journeyexpectations
- Update OpenTelemetry packages
- Update Misc packages

[1.7.1] - 17-03-2024
### Added
- OpenTelemetry support
### Changed 
- Move logic out of controllers

[1.7.0] - 17-03-2024
### Added
- Support for stops along the trip
### Changed
- AffectedStops of disruptions are now SimpleStops's
- NS - If there are no affectedStops defined, unset it and assume it applies to everything

[1.6.0] - 08-03-2024
### Added
- Stop Manager to merge related stops of different suppliers
- A simple mapping system for id mappings of different suppliers
- SimpleStop model
- Added Direciton, LineName and Operator to SimpleRoutePart
### Changed
- Mark a route as "maybe" if:
    - There are routes cancelled for no reason
- Mark a route as "Unknown" if:
    - No routes can be found
- DisruptionController now checks all data suppliers for routes

[1.5.2] - 05-03-2024
### Added
- URL if available for a disruption from NS 
### Changed
- Marked multiple objects as nullable
- Handle NS not providing all data in a calamity

[1.5.1] - 03-03-2024
### Added
- NS Mappings for Bus and Eurostar
### Changed
- Train LegType has been split into RegionalTrain and Train

[1.5.0] - 03-03-2024
### Added
- Added support for new LegType
- Added support for Mapping from a DataSource to the legtype
### Changed
- SimpleRoutePart goes from representing a Station to representing a leg of the journey

[1.4.0] - 02-03-2024
### Added
- Catch API Exceptions from NS
- Added StartDate to SimpleDisruption
- DataSuppliers now have a real StartAsync again

[1.3.0] - 29-02-2024
### Added
- Add track data
### Changed
- Change logic of the possibilities. If all are cancelled, then there is no chance
- Pre-process disruption data for reduced latency on calls

[1.2.3] - 28-02-2024
### Changed
- Dev default port changed
- Take a look at the previous leg for realistic transfer data

[1.2.2] - 28-02-2024
### Changed
- Prod default port to 80

[1.2.1] - 28-02-2024
### Changed
- Change cors policy to include more origins
- Add Log.Logger for initial log lines

[1.2.0] - 28-02-2024
### Added
- Add a readme
### Changed
- Only log full HTTP calls in trace
- Only log partial HTTP calls in debug
- Refactor misc components

[1.1.0] - 28-02-2024
### Added
- Add environment variable support for configuration
### Changed
- Add a data class lib for all models
- Attempt to reformat NS models a bit

[1.0.0] - 28-02-2024
#### Added
- Basic API for pulling disruptions, travel advice and general expectations