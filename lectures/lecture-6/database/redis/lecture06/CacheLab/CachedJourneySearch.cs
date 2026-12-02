using System.Text.Json;
using System.Text.Json.Serialization;
using StackExchange.Redis;

public record CachedResult(
    [property: JsonRequired] int SchemaVersion,
    [property: JsonRequired] DateTimeOffset CachedAtUtc,
    [property: JsonRequired] List<Journey> Items);

public sealed class CachedJourneySearch
{
    private readonly MongoJourneySearch source;
    private readonly IDatabase cache;

    public TimeSpan Expiry { get; set; } =
        TimeSpan.FromSeconds(20);

    private readonly JsonSerializerOptions jsonOptions =
        new(JsonSerializerDefaults.Web);

    public CachedJourneySearch(
        MongoJourneySearch source, IDatabase cache)
    {
        this.source = source;
        this.cache = cache;
    }

    public async Task<List<Journey>> Search(SearchRequest request)
    {
        var key = CacheKey.Build(request);

        Console.WriteLine($"Cache key: {key}");

        try
        {
            var value = await cache.StringGetAsync(key);

            if (value.HasValue)
            {
                try
                {
                    var cached = JsonSerializer.Deserialize<CachedResult>(
                        value.ToString(), jsonOptions);

                    if (cached is not null &&
                        cached.SchemaVersion == 2 &&
                        cached.CachedAtUtc != default &&
                        cached.CachedAtUtc <= DateTimeOffset.UtcNow &&
                        cached.Items is not null &&
                        cached.Items.All(IsValidJourney))
                    {
                        Console.WriteLine("hit");
                        return cached.Items;
                    }

                    Console.WriteLine("invalid");
                }
                catch (JsonException)
                {
                    Console.WriteLine("invalid");
                }
            }
        }
        catch (RedisException)
        {
            Console.WriteLine("cache unavailable");
        }

        Console.WriteLine("miss");

        var result = await source.Fetch(request);

        var entry = new CachedResult(
            2, DateTimeOffset.UtcNow, result);

        try
        {
            var json = JsonSerializer.Serialize(entry, jsonOptions);

            await cache.StringSetAsync(key, json, Expiry);
        }
        catch (RedisException)
        {
            Console.WriteLine("cache write failed");
        }

        return result;
    }

    private static bool IsValidJourney(Journey journey)
    {
        return journey is not null &&
            !string.IsNullOrWhiteSpace(journey.CityId) &&
            !string.IsNullOrWhiteSpace(journey.RouteId) &&
            !string.IsNullOrWhiteSpace(journey.FromStopId) &&
            !string.IsNullOrWhiteSpace(journey.ToStopId) &&
            !string.IsNullOrWhiteSpace(journey.TripId) &&
            !string.IsNullOrWhiteSpace(journey.Currency) &&
            journey.DepartureUtc != default &&
            journey.ArrivalUtc > journey.DepartureUtc &&
            journey.AvailableSeats >= 0 &&
            journey.Price >= 0;
    }
}