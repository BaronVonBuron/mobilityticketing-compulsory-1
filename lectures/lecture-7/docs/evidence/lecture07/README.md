# Results

| Data size | Read | Executed commands | Route entities | Trip entities | SQL log |
| --- | --- | ---: | ---: | ---: | --- |
| 4 routes / 9 trips | Baseline | | | | |
| 4 routes / 9 trips | Live board | | | | |
| 200 routes / 100,000 trips | Baseline | | | | |
| 200 routes / 100,000 trips | Live board | | | | |

Show the cancellation, rename, rejected booking and unchanged snapshot. Link to the output and your tests. Put the design sketch and a short explanation in `docs/design.md`.

# Lecture 7 – Implementation and evidence

## Setup

Run the following commands from the lecture-7 directory:

```powershell
docker compose up -d --wait postgres
docker compose build app
docker compose build tests
docker compose run --rm app reset
```

The reset command restores the original fixture containing four routes, nine trips, no bookings and no published snapshots.

For an existing Lecture 7 database volume created before the snapshot schema was introduced, recreate the volume using:

```powershell
docker compose down -v
docker compose up -d --wait postgres
```

This deletes the Lecture 7 database data.

## Implementation

- [Design decisions](../../design.md)
- [Application entry point](../../../src/MobilityTicketing.Lecture07/StudentApplication.cs)
- [Commands](../../../src/MobilityTicketing.Lecture07/Commands/)
- [Queries](../../../src/MobilityTicketing.Lecture07/Queries/)
- [Snapshot schema](../../../database/postgres/lecture07/03-read-model.sql)
- [Student tests](../../../tests/MobilityTicketing.Lecture07.Tests/StudentTests.cs)

## Experiment 1 – Live and published departure boards

The following commands demonstrate the difference between current operational data and immutable published plans:

```powershell
docker compose run --rm app reset
docker compose run --rm app publish morning
docker compose run --rm app cancel T102
docker compose run --rm app rename R1 "City Ring"
docker compose run --rm app overview
docker compose run --rm app snapshot morning
docker compose run --rm app publish morning
docker compose run --rm app publish morning 2026-10-23T07:00:00Z 2026-10-23T08:00:00Z
docker compose run --rm app publish updated
docker compose run --rm app snapshot updated
```

### Results

| Read model | Route name | Scheduled trips | Next departure UTC |
|---|---|---:|---|
| Original published plan | City Loop | 2 | 06:00 |
| Current live board | City Ring | 1 | 06:20 |
| Newly published plan | City Ring | 1 | 06:20 |

The original snapshot preserves the published values despite subsequent cancellation and renaming.

Republishing the same snapshot ID and window does not replace the original snapshot. Republishing the ID with a different window produces a conflict.

## Experiment 2 – Booking and idempotency

```powershell
docker compose run --rm app reset
docker compose run --rm app cancel T102
docker compose run --rm app book T201 campus-1
docker compose run --rm app book T201 campus-1
docker compose run --rm app book T102 fresh-request
docker compose run --rm app book T101 campus-1
docker compose run --rm app book missing missing-request
```

### Results

| Scenario | Observed result |
|---|---|
| First booking of T201 | Booked |
| Retry with identical request ID | AlreadyBooked |
| New booking of cancelled T102 | Cancelled |
| Existing request ID used for another trip | RequestConflict |
| Booking a missing trip | NotFound |

Both successful booking responses returned the same receipt:

```json
{
  "RequestId": "campus-1",
  "TripId": "T201",
  "BookedAtUtc": "2026-12-02T15:38:47.251085Z"
}
```

The repeated request does not create an additional booking. Booking concurrency and receipt consistency are also verified by automated tests.

## Experiment 3 – Query optimization

The lazy-loading baseline was compared with the DTO projection using the original fixture and a scaled dataset.

### Small dataset

```powershell
docker compose run --rm app reset
docker compose run --rm app baseline
docker compose run --rm app overview
```

### Large dataset

```powershell
docker compose run --rm app scale
docker compose run --rm app baseline
docker compose run --rm app overview
```

### Measurements

| Dataset | Strategy | Database reads | Materialized routes | Materialized trips |
|---|---|---:|---:|---:|
| 4 routes, 9 trips | Lazy baseline | 5 | 4 | 9 |
| 4 routes, 9 trips | DTO projection | 1 | 0 | 0 |
| 200 routes, 100,000 trips | Lazy baseline | 201 | 200 | 100,000 |
| 200 routes, 100,000 trips | DTO projection | 1 | 0 | 0 |

### SQL evidence

- [Small dataset – baseline](logs/20261202T1559010872165Z-baseline-a13ba74b.sql)
- [Small dataset – DTO projection](logs/20261202T1559049766188Z-live-f05300c6.sql)
- [Large dataset – baseline](logs/20261202T1600315766884Z-baseline-e20f5e4a.sql)
- [Large dataset – DTO projection](logs/20261202T1600412540190Z-live-5b4c0a3b.sql)

### Analysis

The baseline demonstrates the N+1 query problem. It retrieves all routes and executes an additional query for each route's trips.

The optimized query performs filtering and aggregation directly in PostgreSQL using COUNT and MIN. Only the required DTO values are returned.

On the small dataset, database reads were reduced by 80%.

On the large dataset, database reads were reduced from 201 to 1, corresponding to approximately 99.5%. Materialization of 100,200 source entities was avoided.

Both implementations returned identical route overview values on the original fixture.

These measurements demonstrate reduced database round trips and entity materialization. They do not establish an equivalent reduction in execution time because latency was not measured.

## Automated tests

Run:

```powershell
docker compose build tests
docker compose run --rm tests
```

### Supplied tests

| Result | Count |
|---|---:|
| Passed | 47 |
| Failed | 0 |
| Skipped | 0 |

The supplied tests verify live queries, booking rules, concurrent requests, snapshot immutability, transaction rollback and time-window validation.

### Additional student tests

Four additional tests were implemented:

| Test | Purpose |
|---|---|
| Booking_does_not_change_live_departure_board | Verifies that booking does not change scheduled-trip counts |
| Multiple_renames_do_not_change_published_history | Verifies historical values remain unchanged after multiple updates |
| Rejected_booking_does_not_reserve_request_id | Verifies that a failed booking does not persist a booking receipt |
| Concurrent_conflicting_requests_create_one_booking | Verifies request ID uniqueness under concurrent conflicting requests |

All additional tests passed.

[Test evidence](tests/)

## Conclusion

The application separates current operational queries, transactional commands and historical published plans.

DTO projection eliminates the N+1 query problem and unnecessary source entity materialization. Published snapshots preserve historical values, while booking always checks authoritative trip data.

Transaction-level locking and explicit retry handling protect booking and publication operations against duplicate or conflicting requests.

The implementation passes the supplied acceptance tests and the additional student tests.

## Restore the original fixture

After completing the scale experiment, restore the original dataset:

```powershell
docker compose run --rm app reset
```