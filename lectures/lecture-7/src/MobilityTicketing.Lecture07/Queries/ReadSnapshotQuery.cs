using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MobilityTicketing.Lecture07.Contracts;
using MobilityTicketing.Lecture07.Data;

namespace MobilityTicketing.Lecture07.Queries;

public static class ReadSnapshotQuery
{
    public static async Task<PublishedSnapshot> ExecuteAsync(
        LectureDbContext db,
        string snapshotId,
        CancellationToken ct = default)
    {
        DatabaseSession.RequireText(
            snapshotId, nameof(snapshotId));

        var snapshot = await db.Snapshots
            .AsNoTracking()
            .SingleOrDefaultAsync(
                s => s.Id == snapshotId, ct);

        if (snapshot is null)
            throw new SnapshotNotFoundException(snapshotId);

        var rows = JsonSerializer
            .Deserialize<List<RouteOverviewDto>>(
                snapshot.RoutesJson)
            ?? throw new InvalidOperationException(
                "Invalid snapshot data.");

        return new PublishedSnapshot(
            snapshot.Id,
            new TimeWindow(
                snapshot.FromUtc,
                snapshot.ToUtc),
            snapshot.PublishedAtUtc,
            rows);
    }
}