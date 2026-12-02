namespace MobilityTicketing.Lecture07.Data;

public class Snapshot
{
    public string Id { get; set; } = null!;

    public DateTime FromUtc { get; set; }

    public DateTime ToUtc { get; set; }

    public DateTime PublishedAtUtc { get; set; }

    public string RoutesJson { get; set; } = null!;
}