const m = db.getSiblingDB("mobility");

print("Rescheduling LAB05-T-OK:");

printjson(
    m.journey_search.updateMany(
        {
            "departures.tripId": "LAB05-T-OK"
        },
        {
            $set: {
                "departures.$[trip].departureUtc":
                    ISODate("2026-10-02T07:05:00Z"),
                "departures.$[trip].arrivalUtc":
                    ISODate("2026-10-02T07:25:00Z")
            }
        },
        {
            arrayFilters: [
                { "trip.tripId": "LAB05-T-OK" }
            ]
        }
    )
);

function searchInterval(start, end) {
    return m.journey_search.aggregate([
        {
            $match: {
                cityId: "CPH",
                fromStopId: "STOP-NORREPORT",
                toStopId: "STOP-AIRPORT"
            }
        },
        {
            $unwind: "$departures"
        },
        {
            $match: {
                "departures.status": "Scheduled",
                "departures.departureUtc": {
                    $gte: start,
                    $lt: end
                }
            }
        },
        {
            $project: {
                _id: 0,
                tripId: "$departures.tripId",
                departureUtc: "$departures.departureUtc",
                arrivalUtc: "$departures.arrivalUtc"
            }
        },
        {
            $sort: { departureUtc: 1 }
        }
    ]).toArray();
}

print("Search from 06:00 to 07:00:");
printjson(searchInterval(
    ISODate("2026-10-02T06:00:00Z"),
    ISODate("2026-10-02T07:00:00Z")
));

print("Search from 07:00 to 08:00:");
printjson(searchInterval(
    ISODate("2026-10-02T07:00:00Z"),
    ISODate("2026-10-02T08:00:00Z")
));