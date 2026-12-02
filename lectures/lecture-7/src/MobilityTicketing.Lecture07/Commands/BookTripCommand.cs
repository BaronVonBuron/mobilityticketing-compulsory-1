using Microsoft.EntityFrameworkCore;
using MobilityTicketing.Lecture07.Contracts;
using MobilityTicketing.Lecture07.Data;

namespace MobilityTicketing.Lecture07.Commands;

public static class BookTripCommand
{
    public static async Task<BookingResult> ExecuteAsync(
        string connection,
        TimeProvider clock,
        string tripId,
        string requestId,
        CancellationToken ct = default)
    {
        DatabaseSession.RequireText(tripId, nameof(tripId));
        DatabaseSession.RequireText(requestId, nameof(requestId));

        return await DatabaseSession.WriteAsync(
            connection,
            $"book:{requestId}",
            async db =>
            {
                var existing = await db.Bookings
                    .SingleOrDefaultAsync(
                        b => b.RequestId == requestId, ct);

                if (existing is not null)
                {
                    if (existing.TripId != tripId)
                        return new BookingResult(
                            BookingStatus.RequestConflict);

                    return new BookingResult(
                        BookingStatus.AlreadyBooked,
                        new BookingReceipt(
                            existing.RequestId,
                            existing.TripId,
                            existing.BookedAtUtc));
                }

                var trip = await DatabaseSession.LockTripAsync(
                    db, tripId, ct);

                if (trip is null)
                    return new BookingResult(
                        BookingStatus.NotFound);

                if (trip.Status != "Scheduled")
                    return new BookingResult(
                        BookingStatus.Cancelled);

                var now = clock.GetUtcNow().UtcDateTime;

                var bookedAt = now.AddTicks(
                    -(now.Ticks % TimeSpan.TicksPerMicrosecond));

                var booking = new Booking
                {
                    RequestId = requestId,
                    TripId = tripId,
                    BookedAtUtc = bookedAt
                };

                db.Bookings.Add(booking);

                return new BookingResult(
                    BookingStatus.Booked,
                    new BookingReceipt(
                        booking.RequestId,
                        booking.TripId,
                        booking.BookedAtUtc));
            },
            ct);
    }
}