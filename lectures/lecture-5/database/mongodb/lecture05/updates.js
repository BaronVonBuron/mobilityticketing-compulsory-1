const m = db.getSiblingDB("mobility");

function cancelTrip() {
    return m.journey_search.updateMany(
        {
            _id: /^LAB05:/,
            "departures.tripId": "LAB05-T-OK"
        },
        {
            $set: {
                "departures.$[trip].status": "Cancelled"
            }
        },
        {
            arrayFilters: [
                {
                    "trip.tripId": "LAB05-T-OK"
                }
            ]
        }
    );
}

function inspectTrip() {
    printjson(
        m.journey_search.aggregate([
            {
                $unwind: "$departures"
            },
            {
                $match: {
                    "departures.tripId": "LAB05-T-OK"
                }
            },
            {
                $project: {
                    _id: 1,
                    fromStopId: 1,
                    toStopId: 1,
                    tripId: "$departures.tripId",
                    status: "$departures.status"
                }
            }
        ]).toArray()
    );
}

print("Before cancellation:");
inspectTrip();

print("First cancellation:");
printjson(cancelTrip());

print("After cancellation:");
inspectTrip();

print("Second cancellation:");
printjson(cancelTrip());