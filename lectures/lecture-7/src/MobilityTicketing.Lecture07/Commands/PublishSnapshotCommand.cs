using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MobilityTicketing.Lecture07.Contracts;
using MobilityTicketing.Lecture07.Data;
using MobilityTicketing.Lecture07.Queries;

namespace MobilityTicketing.Lecture07.Commands;

public static class PublishSnapshotCommand
{
    public static Task<PublishResult> ExecuteAsync(
        string connection,
        TimeProvider clock,
        ApplicationHooks hooks,
        string snapshotId,
        TimeWindow window,
        CancellationToken ct = default)
    {
        DatabaseSession.RequireText(
            snapshotId, nameof(snapshotId));

        window.Validate();

        return DatabaseSession.WriteAsync(
            connection,
            $"publish:{snapshotId}",
            async db =>
            {
                var existing = await db.Snapshots
                    .SingleOrDefaultAsync(
                        s => s.Id == snapshotId, ct);

                if (existing is not null)
                {
                    if (existing.FromUtc != window.FromUtc ||
                        existing.ToUtc != window.ToUtc)
                    {
                        throw new SnapshotConflictException(
                            snapshotId);
                    }

                    return PublishResult.AlreadyPublished;
                }

                var rows =
                    await LiveRouteOverviewQuery.ExecuteAsync(
                        db, window, ct);

                var now = clock.GetUtcNow().UtcDateTime;

                var publishedAt = now.AddTicks(
                    -(now.Ticks % TimeSpan.TicksPerMicrosecond));

                db.Snapshots.Add(new Snapshot
                {
                    Id = snapshotId,
                    FromUtc = window.FromUtc,
                    ToUtc = window.ToUtc,
                    PublishedAtUtc = publishedAt,
                    RoutesJson = JsonSerializer.Serialize(rows)
                });

                return PublishResult.Published;
            },
            ct,
            beforeCommit: hooks.BeforePublishCommit);
    }
}