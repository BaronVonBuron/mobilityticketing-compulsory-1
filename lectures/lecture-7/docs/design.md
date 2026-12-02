# Lecture 7 – Design decisions

## Architecture

The application separates commands that modify data from queries that retrieve data. StudentApplication acts as the entry point and delegates operations to dedicated command and query classes.

### Data model

| Table | Responsibility |
|---|---|
| routes | Current route identifiers and names |
| trips | Scheduled departures and current trip status |
| bookings | Booking receipts identified by unique request IDs |
| published_snapshots | Immutable published plans containing the requested window, publication timestamp and route overview as JSONB |

The routes and trips tables remain the authoritative source for current operational data. Published snapshots contain copies of the displayed values rather than references to mutable source entities.

### Command and query paths

```mermaid
flowchart TD
    A[StudentApplication]
    A --> C[Commands]
    A --> Q[Queries]

    C --> CT[CancelTripCommand]
    C --> RR[RenameRouteCommand]
    C --> BT[BookTripCommand]
    C --> PS[PublishSnapshotCommand]

    Q --> LQ[LiveRouteOverviewQuery]
    Q --> SQ[ReadSnapshotQuery]

    CT --> T[(Trips)]
    RR --> R[(Routes)]
    BT --> T
    BT --> B[(Bookings)]

    PS --> LQ
    PS --> S[(Published snapshots)]

    LQ --> R
    LQ --> T
    SQ --> S
```

## Decision 1 – Live queries versus maintained read models

Two approaches were considered for the live departure board: calculating the overview on request or maintaining a separate summary table whenever source data changes.

The on-request approach was selected because the application supports arbitrary UTC time windows. PostgreSQL calculates the scheduled-trip count and next departure directly from the authoritative route and trip tables. Cancellation and route renaming are therefore reflected immediately without requiring additional synchronization.

A maintained summary table could reduce repeated aggregation work, but it would introduce additional update logic and consistency requirements. Supporting arbitrary time windows would also make the summary structure more complicated.

Published plans have different consistency requirements because they must preserve historical values. These are stored separately as immutable JSONB snapshots containing the displayed route information, time window and publication timestamp.

This combination provides current operational information while preserving published history. Its main limitation is that live aggregation must be repeated for every request. Execution plans and latency should be investigated if query traffic increases.

## Decision 2 – Entity loading versus DTO projection

The original implementation uses lazy loading, retrieving routes first and subsequently loading trips for each route. This creates an N+1 query problem.

An alternative is eager loading using Include. This can reduce database round trips but still retrieves and materializes complete route and trip entities, including fields that are unnecessary for the departure board.

The selected implementation uses DTO projection. PostgreSQL performs filtering, COUNT and MIN calculations directly, returning only the route identifier, route name, scheduled-trip count and next departure.

The query includes all routes, including those without scheduled departures in the requested window.

Measurements demonstrate that DTO projection requires one database read and zero materialized route or trip entities for both the small and large datasets.

## Booking rules and transaction boundaries

Booking uses the authoritative trip status rather than information from a published snapshot.

The booking transaction:

1. Validates the trip ID and request ID.
2. Acquires a transaction-level advisory lock for the request ID.
3. Checks whether the request already has a booking.
4. Returns the original receipt for an identical successful request.
5. Rejects reuse of the request ID for another trip.
6. Locks the authoritative trip row.
7. Rejects missing or cancelled trips.
8. Creates and commits the booking receipt for a scheduled trip.

Booking and cancellation acquire a lock on the same trip row, preventing conflicting operations from independently acting on outdated trip status.

Cancellation changes the trip status without deleting the trip.

## Snapshot publication and retries

Publication validates the snapshot ID and time window before accessing the database.

A transaction-level advisory lock serializes publication attempts using the same snapshot ID.

If the snapshot already exists with the same window, the operation returns AlreadyPublished without replacing the stored values. Reusing the ID with a different window produces an explicit conflict.

For a new snapshot, the live overview is calculated and stored together with the publication timestamp and requested window within one transaction.

If publication fails before the transaction commits, the operation is rolled back.

Snapshot retrieval uses one database read and does not load current route or trip entities.

## Time-window validation

Time windows must:

- Use UTC timestamps.
- Have an end timestamp greater than the start timestamp.
- Have a maximum duration of 24 hours.
- Use whole-microsecond precision.

Invalid windows are rejected before database access. Requested windows are never rounded.

Generated booking and publication timestamps are normalized to PostgreSQL's microsecond precision to ensure consistent stored values and retry responses.

## Limitations and future improvements

The experiments measure database reads and entity materialization rather than execution latency or throughput.

Although the DTO projection eliminates the N+1 query problem, PostgreSQL still performs aggregation work. EXPLAIN ANALYZE and concurrent load testing would help evaluate indexing, execution plans and performance under realistic workloads.

JSONB snapshots are suitable for retrieving complete published plans, but a normalized header/detail structure could be preferable if individual historical route records frequently needed to be searched or analyzed.