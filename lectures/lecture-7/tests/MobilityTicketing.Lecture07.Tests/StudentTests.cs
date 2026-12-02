using Microsoft.EntityFrameworkCore;
using MobilityTicketing.Lecture07.Contracts;
using Xunit;

namespace MobilityTicketing.Lecture07.Tests;

[Trait("Category", "Student")]
public class StudentTests : Fixture
{
    [Fact]
    public async Task Booking_does_not_change_live_departure_board()
    {
        var before = await App.ReadOverviewAsync(TimeWindow.Morning);

        var booking = await App.BookTripAsync("T201", "student-1");

        var after = await App.ReadOverviewAsync(TimeWindow.Morning);

        Assert.Equal(BookingStatus.Booked, booking.Status);
        AssertRows(before, after);
    }

    [Fact]
    public async Task Multiple_renames_do_not_change_published_history()
    {
        await App.PublishSnapshotAsync("original", TimeWindow.Morning);

        await App.RenameRouteAsync("R1", "City Ring");
        await App.RenameRouteAsync("R1", "City Express");

        var snapshot = await App.ReadSnapshotAsync("original");
        var live = await App.ReadOverviewAsync(TimeWindow.Morning);

        Assert.Equal(
            "City Loop",
            snapshot.Routes.Single(r => r.RouteId == "R1").RouteName);

        Assert.Equal(
            "City Express",
            live.Single(r => r.RouteId == "R1").RouteName);
    }

    [Fact]
    public async Task Rejected_booking_does_not_reserve_request_id()
    {
        await App.CancelTripAsync("T102");

        var rejected = await App.BookTripAsync("T102", "student-2");

        Assert.Equal(BookingStatus.Cancelled, rejected.Status);

        var accepted = await App.BookTripAsync("T201", "student-2");

        Assert.Equal(BookingStatus.Booked, accepted.Status);

        await using var db = Db();

        Assert.Equal(1, await db.Bookings.CountAsync());
    }

    [Fact]
    public async Task Concurrent_conflicting_requests_create_one_booking()
    {
        var results = await Task.WhenAll(
            App.BookTripAsync("T101", "student-3"),
            App.BookTripAsync("T201", "student-3"));

        Assert.Single(
            results, r => r.Status == BookingStatus.Booked);

        Assert.Single(
            results, r => r.Status == BookingStatus.RequestConflict);

        await using var db = Db();

        Assert.Equal(1, await db.Bookings.CountAsync());
    }
}