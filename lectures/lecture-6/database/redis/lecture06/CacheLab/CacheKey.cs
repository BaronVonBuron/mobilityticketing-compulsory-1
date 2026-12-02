using System.Globalization;

public static class CacheKey
{
    private static string Part(string value) =>
        Uri.EscapeDataString(value);

    private static string Instant(DateTimeOffset value) =>
        value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    public static string Build(SearchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.CityId) ||
            string.IsNullOrWhiteSpace(request.FromStopId) ||
            string.IsNullOrWhiteSpace(request.ToStopId))
        {
            throw new ArgumentException("IDs must not be empty.");
        }

        if (request.End <= request.Start)
        {
            throw new ArgumentException("End must be after start.");
        }

        return string.Join(":",
            "search",
            "LAB06",
            "v2",
            Part(request.CityId),
            Part(request.FromStopId),
            Part(request.ToStopId),
            Part(Instant(request.Start)),
            Part(Instant(request.End)));
    }
}