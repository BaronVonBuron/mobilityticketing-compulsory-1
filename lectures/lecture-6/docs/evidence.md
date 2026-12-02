# Lecture 6 – Redis: Caching Journey Search

## 1. Redis setup and expiry

Redis was introduced as a disposable cache for the MobilityTicketing journey search. Redis persistence is disabled, as the cache is not intended to be a source of truth.

The services can be started using:

```powershell
docker compose up -d mongo redis
docker compose exec -T redis redis-cli PING
```

The existing MongoDB search was verified before implementing caching. The morning search returned `LAB05-T-OK` with one MongoDB call.

### Expiry experiment

The following commands were executed:

```redis
SET stop:LAB06:STOP-NORREPORT "Norreport" EX 20
GET stop:LAB06:STOP-NORREPORT
TTL stop:LAB06:STOP-NORREPORT
```

| Operation | Result |
|---|---|
| SET | OK |
| GET before expiry | Norreport |
| TTL before expiry | 19 |
| GET after expiry | nil |
| TTL after expiry | -2 |

The experiment demonstrates that Redis automatically expires cached values. A TTL of -2 indicates that the key no longer exists.

## 2. Cache key design

### Incomplete cache key

The following deliberately incomplete cache key was tested:

```text
search:LAB06:CPH:STOP-NORREPORT:STOP-AIRPORT
```

The morning search result was stored with a five-minute expiry.

| Search | Returned trip IDs |
|---|---|
| Morning search (06:00–07:00 UTC) | LAB05-T-OK |
| Evening search (18:00–19:00 UTC) | [] |
| Result retrieved from Redis | LAB05-T-OK |

The incomplete key does not include the requested time window. Consequently, different searches can share the same cache entry and return incorrect results.

### Complete cache key

The complete cache key includes:

- Format version
- City ID
- Origin stop ID
- Destination stop ID
- Start time
- End time

Example:

```text
search:LAB06:v2:CPH:STOP-NORREPORT:STOP-AIRPORT:2026-10-02T06%3A00%3A00.0000000Z:2026-10-02T07%3A00%3A00.0000000Z
```

The implementation normalizes timestamps to UTC and escapes separators using `Uri.EscapeDataString`. IDs remain case-sensitive. Empty IDs and invalid time ranges are rejected before accessing Redis.

### Key function tests

| Test | Result |
|---|---|
| Different morning and evening time windows | PASS |
| Reversed origin and destination | PASS |
| Equivalent instants with different UTC offsets | PASS |
| Stop IDs containing separators | PASS |

All four tests passed.

The implementation can be found in [CacheKey.cs](../../../database/redis/lecture06/CacheLab/CacheKey.cs).

## 3. Cache-aside implementation

The cache-aside pattern was implemented in `CachedJourneySearch`.

The search follows these steps:

1. Validate the search request and construct the cache key.
2. Attempt to retrieve the cached result from Redis.
3. Return the cached result if it is valid.
4. Query MongoDB if the cache entry is missing, invalid or unavailable.
5. Store the MongoDB result in Redis with an expiry.
6. Return the search result.

The default expiry is 20 seconds and can be configured for individual experiments.

The cached value contains a schema version, a UTC timestamp and an array of journey results.

Example format:

```json
{
  "schemaVersion": 2,
  "cachedAtUtc": "2026-12-02T14:00:00Z",
  "items": []
}
```

The timestamp is generated dynamically when the result is cached.

Empty search results are also cached, preventing repeated MongoDB queries for searches without matching departures.

Cached values are validated before use. Invalid JSON, incorrect schema versions, missing fields and invalid journey data are treated as cache misses.

The expiry is set when writing the cache entry and is not renewed when reading it.

The implementation reuses one Redis connection multiplexer.

If Redis is unavailable, the application attempts to retrieve the result from MongoDB. If writing to Redis fails, the MongoDB result is still returned. If MongoDB also fails, a search error is reported instead of returning a misleading empty result.

Implementation: [CachedJourneySearch.cs](../../../database/redis/lecture06/CacheLab/CachedJourneySearch.cs).

## 4. Cached search experiments

The experiments were automated in `Program.cs`.

The morning search uses the complete cache key described in Section 2. The evening search uses the same city and stops but a time window of 18:00–19:00 UTC.

### Results

| Test | Behaviour | Data source | Trip IDs | MongoDB calls | Elapsed time |
|---|---|---|---|---:|---:|
| A1 – Morning search | Miss | MongoDB | LAB05-T-OK | 1 | 77 ms |
| A2 – Repeat morning search | Hit | Redis | LAB05-T-OK | 0 | 10 ms |
| B1 – Evening search | Miss | MongoDB | [] | 1 | 4 ms |
| B2 – Repeat evening search | Hit | Redis | [] | 0 | 1 ms |
| C – Expired morning search | Miss | MongoDB | LAB05-T-OK | 1 | 7 ms |
| D1 – Invalid JSON | Invalid, miss | MongoDB | LAB05-T-OK | 1 | 25 ms |
| D2 – Wrong schema version | Invalid, miss | MongoDB | LAB05-T-OK | 1 | 10 ms |
| D3 – Missing items | Invalid, miss | MongoDB | LAB05-T-OK | 1 | 9 ms |

A total of eight searches were performed, resulting in six MongoDB calls.

The morning cache hit took 10 ms compared to 77 ms for the initial cache miss. The evening cache hit also avoided a MongoDB query despite returning an empty result.

The expiry experiment reduced the remaining lifetime of the morning key to one second and waited until the key no longer existed.

All three invalid cache entries were detected and replaced with valid MongoDB results.

The measurements demonstrate that caching can reduce database calls and response times. However, these individual measurements are not sufficient to establish general performance improvements under production workloads.

## 5. Cache invalidation

The cache expiry was temporarily increased to five minutes to demonstrate stale cached data.

The morning search was cached before cancelling `LAB05-T-OK` in MongoDB. Every embedded copy of the departure was targeted by the cancellation update.

### Results

| Search | Data source | Trip IDs | MongoDB calls | Elapsed time |
|---|---|---|---:|---:|
| Before cancellation | MongoDB | LAB05-T-OK | 1 | 4 ms |
| Uncached after cancellation | MongoDB | [] | 1 | Not measured |
| Cached after cancellation | Redis | LAB05-T-OK | 0 | 2 ms |
| After cache invalidation | MongoDB | [] | 1 | 5 ms |

Before invalidation, the passenger could still see the cancelled departure because Redis contained the previous search result.

Deleting the exact cache key forced the next search to retrieve updated information from MongoDB.

### Delayed updates

If MongoDB had not yet received the cancellation, invalidating Redis would not necessarily solve the problem. The next search could retrieve outdated information from MongoDB and cache it again.

The freshness of the cache therefore also depends on the freshness of the underlying read model.

### Race condition

An in-progress search could retrieve a scheduled departure from MongoDB immediately before a cancellation occurs.

The cancellation could then update MongoDB and invalidate the Redis entry. However, the original search might finish afterwards and write its outdated result back into Redis.

This creates a race condition between cache population and invalidation.

The experiment demonstrates the limitation, but a solution to this race condition has not been implemented.

The cache expiry was restored to 20 seconds, and the MongoDB test data was reset before continuing.

## 6. Connection failure handling

Two failure scenarios were tested, followed by restoring both services.

### Test A – Redis unavailable

Redis was stopped using:

```powershell
docker compose stop redis
```

The search was executed using:

```powershell
dotnet run --project database/redis/lecture06/CacheLab -- outage
```

The application reported that the cache was unavailable and that the cache write failed. However, it successfully returned `LAB05-T-OK` from MongoDB.

### Test B – Redis and MongoDB unavailable

MongoDB was also stopped:

```powershell
docker compose stop mongo
```

The search reported a MongoDB server selection timeout. It did not return an empty result to disguise the failure.

### Service restoration

Both services were restarted:

```powershell
docker compose start mongo redis
```

The search successfully returned `LAB05-T-OK` again.

### Results

| Scenario | Result | MongoDB calls attempted | Elapsed time |
|---|---|---:|---:|
| Redis unavailable | LAB05-T-OK | 1 | 11,997 ms |
| Both services unavailable | Search error | 1 | 8,125 ms |
| Both services restored | LAB05-T-OK | 1 | 139 ms |

The Redis connection and asynchronous operation timeouts were configured to 500 ms. However, the measured search duration during the Redis outage was approximately 12 seconds.

Configured timeouts do not necessarily represent the total duration of a search, as connection handling, queued operations and multiple cache operations can contribute to the waiting time.

The measurements exclude the initial Redis connection setup.

The application handles failures correctly, but reducing the fallback latency is a potential improvement.

## 7. Concurrent searches

Ten concurrent requests for the same journey were executed against an empty cache.

An artificial delay of 200 ms was introduced immediately before the MongoDB query to increase the likelihood of concurrent cache misses.

The same batch was then executed again while the cache was populated.

```powershell
dotnet run --project database/redis/lecture06/CacheLab -- concurrency
```

### Results

| Measurement | Cold cache | Warm cache |
|---|---:|---:|
| Concurrent requests | 10 | 10 |
| MongoDB calls | 10 | 0 |
| Elapsed time | 462 ms | 25 ms |
| All results correct | True | True |

During the first batch, all ten requests encountered a cache miss before any request populated Redis. Consequently, all ten requests queried MongoDB.

This behaviour is known as a cache stampede.

During the second batch, the cached result was available, and no MongoDB calls were necessary.

A possible improvement would be to coordinate concurrent requests for the same cache key so that only one request queries MongoDB while the others wait for the result.

This improvement was not implemented, as it was optional for the exercise.

The artificial delay was removed after the experiment. Because of this artificial delay, the measurements should not be interpreted as a production performance benchmark.

## 8. Atomic seat counter

### Trip-specific availability

Two separate availability keys were created:

| Key | Stored value |
|---|---:|
| availability:LAB06:TRIP-ONE | 0 |
| availability:LAB06:TRIP-TWO | 10 |

Both keys were configured with a 60-second expiry.

A key containing only the route and date would not be sufficient because different trips on the same route and date can have different numbers of available seats.

A stored zero indicates that no seats are available. A missing key indicates that availability is unknown and must be retrieved from the authoritative data source.

### Atomic decrement

A Lua script was used to check and decrement the seat counter atomically.

The script:

- Rejects missing availability values.
- Rejects invalid or negative availability values.
- Returns -1 if no seats remain.
- Decrements the counter if at least one seat is available.

### Results

| Operation | Result |
|---|---|
| Initial availability | 1 |
| First decrement | 0 |
| Second decrement | -1 |
| Remaining availability | 0 |
| Decrement after deleting the key | availability unknown |

The experiment demonstrates that Redis can execute the availability check and decrement as one atomic operation, preventing another request from modifying the counter between these operations.

However, the script does not reserve a seat in PostgreSQL, create a ticket or process a payment.

Redis atomicity only applies to the Redis operation. Completing a ticket purchase requires authoritative database operations and appropriate transaction handling.

PostgreSQL remains the source of truth for ticket purchases and seat availability.

Implementation: [decrement_if_positive.lua](../../../database/redis/lecture06/decrement_if_positive.lua).

## 9. Redis caching strategy

Route and stop information were tested using the Redis `SET`, `GET` and `DEL` commands.

Example route value:

```redis
SET route:LAB06:LINE-M2 "Metro M2" EX 86400
GET route:LAB06:LINE-M2
DEL route:LAB06:LINE-M2
```

Example stop value:

```redis
SET stop:LAB06:STOP-NORREPORT "Norreport" EX 86400
GET stop:LAB06:STOP-NORREPORT
DEL stop:LAB06:STOP-NORREPORT
```

### Proposed caching strategy

| Data | Example key | Example value | Source database | Chosen TTL |
|---|---|---|---|---|
| Search results | search:LAB06:v2:CPH:STOP-NORREPORT:STOP-AIRPORT:... | JSON journey results | MongoDB read model | 60 seconds |
| Trip availability | availability:LAB06:TRIP-ONE | 10 | PostgreSQL | 10 seconds |
| Route information | route:LAB06:LINE-M2 | Metro M2 | PostgreSQL | 24 hours |
| Stop information | stop:LAB06:STOP-NORREPORT | Norreport | PostgreSQL | 24 hours |

The chosen expiry times represent proposed values for a production system and have not been established through production measurements.

### Ownership and invalidation

| Data | Responsible component | Invalidation | Fallback |
|---|---|---|---|
| Search results | Journey search and read-model update components | Cancellation, rescheduling, price or availability changes | MongoDB |
| Trip availability | Ticketing or reservation component | Purchase, reservation, cancellation or release of seats | PostgreSQL |
| Route information | Route management component | Route information changes | PostgreSQL |
| Stop information | Stop management component | Stop information changes | PostgreSQL |

Search results and availability change more frequently than route and stop information and therefore require shorter expiry times.

The proposed 30-minute search expiry could expose passengers to outdated departure information for too long.

Similarly, an eight-hour availability expiry would be unsuitable because seat availability can change whenever passengers purchase or cancel tickets.

Route and stop information changes less frequently, making a 24-hour expiry reasonable, provided that changes also trigger invalidation.

### Journey search expiry

A 60-second expiry would be an initial choice outside the lab. This provides an opportunity to reuse popular search results while limiting how long outdated results can remain cached.

The actual lab implementation uses a 20-second expiry.

Even with a short expiry, results can become outdated due to cancellations, rescheduling, price changes, seat purchases or delayed updates to the MongoDB read model.

Two passengers searching one minute apart will only share a cache entry if all five search inputs are identical and the entry is still valid. Different time windows produce different cache keys.

## 10. Design decisions and limitations

### Decision 1 – Complete, versioned cache keys

A complete cache key was chosen instead of a key containing only the city, origin and destination.

The incomplete key experiment demonstrated that omitting the time window can return incorrect results.

Including all five inputs, normalizing timestamps and escaping separators prevents the collisions demonstrated in the experiments. The format version also allows the cached data structure to evolve.

### Decision 2 – Cache-aside with database fallback

Cache-aside was chosen instead of making Redis a required data source.

The outage experiment demonstrated that journey searches can continue when Redis is unavailable, provided that MongoDB remains available.

This is appropriate because Redis is a disposable cache rather than an authoritative database.

### Limitations and next steps

The implementation has several limitations:

- Redis outages can introduce significant fallback latency.
- Concurrent cache misses can cause duplicate MongoDB queries.
- Cache invalidation can race with in-progress searches.
- Cached availability is not sufficient to guarantee a successful ticket purchase.
- The experiments use a small fixture rather than a production workload.

A relevant next step would be to investigate and reduce Redis outage latency, potentially using fail-fast behaviour or a circuit breaker.

The Lecture 6 implementation uses the embedded MongoDB journey search supplied by the starter project. The cache wrapper is independent of the underlying document structure, but integration with the alternative trip-based model explored in Lecture 5 has not been implemented or verified.

## 11. Running and verifying the implementation

Run the following commands from the `lectures/lecture-6` directory.

### Start services and reset test data

```powershell
docker compose up -d mongo redis
docker compose exec -T redis redis-cli PING
docker compose exec -T mongo mongosh --quiet --file /scripts/lecture05/reset.js
```

### Build the application

```powershell
dotnet build database/redis/lecture06/CacheLab
```

### Run cache and invalidation experiments

```powershell
dotnet run --project database/redis/lecture06/CacheLab
```

The application executes the cached search tests and pauses during the invalidation experiment.

While paused, open another terminal and connect to MongoDB:

```powershell
docker compose exec mongo mongosh mobility
```

Cancel the departure:

```javascript
db.journey_search.updateMany(
    {
        _id: /^LAB05:/,
        "departures.tripId": "LAB05-T-OK"
    },
    {
        $set: {
            "departures.$[trip].status": "Cancelled"
        }
    },
    {
        arrayFilters: [
            { "trip.tripId": "LAB05-T-OK" }
        ]
    }
)
```

Return to the application and press Enter to complete the invalidation experiment.

Reset the MongoDB fixture afterwards.

### Run connection failure experiments

```powershell
docker compose stop redis
dotnet run --project database/redis/lecture06/CacheLab -- outage

docker compose stop mongo
dotnet run --project database/redis/lecture06/CacheLab -- outage

docker compose start mongo redis
dotnet run --project database/redis/lecture06/CacheLab -- outage
```

### Run concurrent search experiments

```powershell
dotnet run --project database/redis/lecture06/CacheLab -- concurrency
```

### Run atomic seat counter experiment

```powershell
docker compose exec -T redis redis-cli SET availability:LAB06:TRIP-ONE 1 EX 60

docker compose exec -T redis redis-cli --eval /scripts/lecture06/decrement_if_positive.lua availability:LAB06:TRIP-ONE

docker compose exec -T redis redis-cli --eval /scripts/lecture06/decrement_if_positive.lua availability:LAB06:TRIP-ONE

docker compose exec -T redis redis-cli GET availability:LAB06:TRIP-ONE

docker compose exec -T redis redis-cli DEL availability:LAB06:TRIP-ONE

docker compose exec -T redis redis-cli --eval /scripts/lecture06/decrement_if_positive.lua availability:LAB06:TRIP-ONE
```

### Relevant files

- [Program.cs](../../../database/redis/lecture06/CacheLab/Program.cs)
- [CacheKey.cs](../../../database/redis/lecture06/CacheLab/CacheKey.cs)
- [CachedJourneySearch.cs](../../../database/redis/lecture06/CacheLab/CachedJourneySearch.cs)
- [MongoJourneySearch.cs](../../../database/redis/lecture06/CacheLab/MongoJourneySearch.cs)
- [Cache key experiment](../../../database/redis/lecture06/CacheLab/Experiments/CacheKeyExperiment.txt)
- [Lua seat counter](../../../database/redis/lecture06/decrement_if_positive.lua)
