const m = db.getSiblingDB("mobility");

function inspectSearches() {
    const start = ISODate("2026-10-02T06:00:00Z");
    const end = ISODate("2026-10-02T07:00:00Z");

    for (const destination of [
        "STOP-AIRPORT",
        "STOP-CENTRAL"
    ]) {
        print(`Nørreport to ${destination}:`);

        printjson(
            m.journey_search.aggregate([
                {
                    $match: {
                        cityId: "CPH",
                        fromStopId: "STOP-NORREPORT",
                        toStopId: destination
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
                        status: "$departures.status"
                    }
                }
            ]).toArray()
        );
    }
}

print("Before introducing inconsistency:");
inspectSearches();

print("Cancelling trip only in document A:");

printjson(
    m.journey_search.updateOne(
        {
            _id: "LAB05:A",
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
);

print("Inconsistent search results:");
inspectSearches();

print("Repairing all copies:");

printjson(
    m.journey_search.updateMany(
        {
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
);

print("Search results after repair:");
inspectSearches();