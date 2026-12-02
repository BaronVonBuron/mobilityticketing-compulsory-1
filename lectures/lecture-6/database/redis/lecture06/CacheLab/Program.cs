using System.Diagnostics;
using StackExchange.Redis;

var source = new MongoJourneySearch();

var morning = new SearchRequest(
    "CPH", "STOP-NORREPORT", "STOP-AIRPORT",
    DateTimeOffset.Parse("2026-10-02T06:00:00Z"),
    DateTimeOffset.Parse("2026-10-02T07:00:00Z"));

var evening = morning with
{
    Start = DateTimeOffset.Parse("2026-10-02T18:00:00Z"),
    End = DateTimeOffset.Parse("2026-10-02T19:00:00Z")
};

var options = ConfigurationOptions.Parse("127.0.0.1:6379");
options.AbortOnConnectFail = false;
options.ConnectTimeout = 500;
options.AsyncTimeout = 500;
options.ConnectRetry = 1;

using var redis = await ConnectionMultiplexer.ConnectAsync(options);

var cache = redis.GetDatabase();
var cachedSearch = new CachedJourneySearch(source, cache);

var morningKey = CacheKey.Build(morning);
var eveningKey = CacheKey.Build(evening);

async Task RunSearch(string name, SearchRequest request)
{
    Console.WriteLine($"\n--- {name} ---");

    var callsBefore = source.Calls;
    var stopwatch = Stopwatch.StartNew();

    try
    {
        var result = await cachedSearch.Search(request);

        Console.WriteLine(
            $"Trip IDs: [{string.Join(", ", result.Select(j => j.TripId))}]");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Search error: {ex.Message}");
    }

    stopwatch.Stop();

    Console.WriteLine($"MongoDB calls this search: {source.Calls - callsBefore}");
    Console.WriteLine($"Total MongoDB calls: {source.Calls}");
    Console.WriteLine($"Elapsed time: {stopwatch.ElapsedMilliseconds} ms");
}

// Section 6: Connection failure experiments
if (args.Contains("outage"))
{
    await RunSearch("F - Connection failure test", morning);
    return;
}

// Section 7: Concurrent searches
if (args.Contains("concurrency"))
{
    await cache.KeyDeleteAsync(morningKey);

    source.DelayMilliseconds = 200;

    async Task RunBatch(string name)
    {
        Console.WriteLine($"\n--- {name} ---");

        var callsBefore = source.Calls;
        var stopwatch = Stopwatch.StartNew();

        var results = await Task.WhenAll(
            Enumerable.Range(0, 10)
                .Select(_ => cachedSearch.Search(morning)));

        stopwatch.Stop();

        Console.WriteLine($"Requests: {results.Length}");
        Console.WriteLine(
            $"MongoDB calls: {source.Calls - callsBefore}");
        Console.WriteLine(
            $"Elapsed time: {stopwatch.ElapsedMilliseconds} ms");

        Console.WriteLine(
            $"All results correct: {results.All(r =>
                r.Count == 1 &&
                r[0].TripId == "LAB05-T-OK")}");
    }

    try
    {
        await RunBatch("G1 - Cold cache");
        await RunBatch("G2 - Warm cache");
    }
    finally
    {
        source.DelayMilliseconds = 0;
    }

    return;
}

// Test A: Repeat a search
await cache.KeyDeleteAsync(morningKey);

await RunSearch("A1 - Morning search", morning);
await RunSearch("A2 - Repeat morning search", morning);

// Test B: Cache an empty result
await cache.KeyDeleteAsync(eveningKey);

await RunSearch("B1 - Evening search", evening);
await RunSearch("B2 - Repeat evening search", evening);

// Test C: Expire a result
await cache.KeyExpireAsync(morningKey, TimeSpan.FromSeconds(1));

while (await cache.KeyExistsAsync(morningKey))
{
    await Task.Delay(200);
}

await RunSearch("C - Expired morning search", morning);

// Test D: Invalid cached values
await cache.StringSetAsync(
    morningKey, "not-json", TimeSpan.FromSeconds(20));

await RunSearch("D1 - Invalid JSON", morning);

await cache.StringSetAsync(
    morningKey,
    "{\"schemaVersion\":1,\"cachedAtUtc\":\"2026-10-02T06:00:00Z\",\"items\":[]}",
    TimeSpan.FromSeconds(20));

await RunSearch("D2 - Wrong schema version", morning);

await cache.StringSetAsync(
    morningKey,
    "{\"schemaVersion\":2,\"cachedAtUtc\":\"2026-10-02T06:00:00Z\"}",
    TimeSpan.FromSeconds(20));

await RunSearch("D3 - Missing items", morning);

// Section 5: Cache invalidation
Console.WriteLine("\n=== Section 5: Cache invalidation ===");

cachedSearch.Expiry = TimeSpan.FromMinutes(5);

await cache.KeyDeleteAsync(morningKey);

await RunSearch("E1 - Cache morning departure", morning);

Console.WriteLine("\nCancel LAB05-T-OK in MongoDB.");
Console.WriteLine("Press Enter after cancellation.");
Console.ReadLine();

var uncachedResult = await source.Fetch(morning);

Console.WriteLine(
    $"Uncached trip IDs: [{string.Join(", ", uncachedResult.Select(j => j.TripId))}]");

await RunSearch("E2 - Cached search after cancellation", morning);

await cache.KeyDeleteAsync(morningKey);

await RunSearch("E3 - Search after cache invalidation", morning);

cachedSearch.Expiry = TimeSpan.FromSeconds(20);