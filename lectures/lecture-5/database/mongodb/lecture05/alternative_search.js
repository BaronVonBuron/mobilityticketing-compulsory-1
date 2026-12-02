const m = db.getSiblingDB("mobility");

function searchByTrip(cityId, fromStopId, toStopId, start, end) {
    for (const value of [cityId, fromStopId, toStopId]) {
        if (typeof value !== "string" || value.trim() === "") {
            throw new Error("City and stop IDs must not be empty");
        }
    }

    if (!(start instanceof Date) ||
        !(end instanceof Date) ||
        isNaN(start.getTime()) ||
        isNaN(end.getTime()) ||
        end <= start) {
        throw new Error("Invalid time interval");
    }

    return m.journey_search_by_trip.find(
        {
            cityId: cityId,
            fromStopId: fromStopId,
            toStopId: toStopId,
            status: "Scheduled",
            departureUtc: {
                $gte: start,
                $lt: end
            }
        },
        {
            _id: 0,
            cityId: 1,
            routeId: 1,
            fromStopId: 1,
            toStopId: 1,
            tripId: 1,
            departureUtc: 1,
            arrivalUtc: 1,
            availableSeats: 1,
            price: 1,
            currency: 1
        }
    ).sort({ departureUtc: 1 }).toArray();
}

function test(name, from, to, start, end, expected) {
    const results = searchByTrip(
        "CPH",
        from,
        to,
        ISODate(start),
        ISODate(end)
    );

    const actual = results.map(result => result.tripId);
    const passed = JSON.stringify(actual) === JSON.stringify(expected);

    print(`${passed ? "PASS" : "FAIL"}: ${name}`);

    if (!passed) {
        printjson({ expected, actual });
    }
}

function testInvalid(name, from, to, start, end) {
    try {
        searchByTrip("CPH", from, to, ISODate(start), ISODate(end));
        print(`FAIL: ${name}`);
    } catch (error) {
        print(`PASS: ${name}`);
    }
}

test(
    "Normal search",
    "STOP-NORREPORT", "STOP-AIRPORT",
    "2026-10-02T06:00:00Z", "2026-10-02T07:00:00Z",
    ["LAB05-T-OK"]
);

test(
    "Exclusive end",
    "STOP-NORREPORT", "STOP-AIRPORT",
    "2026-10-02T06:00:00Z", "2026-10-02T06:20:00Z",
    []
);

test(
    "Inclusive start",
    "STOP-NORREPORT", "STOP-AIRPORT",
    "2026-10-02T06:20:00Z", "2026-10-02T07:00:00Z",
    ["LAB05-T-OK"]
);

test(
    "Reverse direction",
    "STOP-AIRPORT", "STOP-NORREPORT",
    "2026-10-02T00:00:00Z", "2026-10-03T00:00:00Z",
    ["LAB05-T-E"]
);

test(
    "Different service date",
    "STOP-NORREPORT", "STOP-AIRPORT",
    "2026-10-03T00:00:00Z", "2026-10-04T00:00:00Z",
    ["LAB05-T-F"]
);

test(
    "Unknown destination",
    "STOP-NORREPORT", "STOP-UNKNOWN",
    "2026-10-02T06:00:00Z", "2026-10-02T07:00:00Z",
    []
);

testInvalid(
    "Invalid time interval",
    "STOP-NORREPORT", "STOP-AIRPORT",
    "2026-10-02T07:00:00Z", "2026-10-02T06:00:00Z"
);

testInvalid(
    "Empty origin",
    "", "STOP-AIRPORT",
    "2026-10-02T06:00:00Z", "2026-10-02T07:00:00Z"
);

print("Cancelling LAB05-T-OK:");

printjson(
    m.journey_search_by_trip.updateMany(
        { tripId: "LAB05-T-OK" },
        {
            $set: { status: "Cancelled" }
        }
    )
);

print("Trip statuses after cancellation:");

printjson(
    m.journey_search_by_trip.find(
        { tripId: "LAB05-T-OK" },
        {
            _id: 0,
            tripId: 1,
            toStopId: 1,
            status: 1
        }
    ).toArray()
);

test(
    "Cancelled trip excluded - Airport",
    "STOP-NORREPORT", "STOP-AIRPORT",
    "2026-10-02T06:00:00Z", "2026-10-02T07:00:00Z",
    []
);

test(
    "Cancelled trip excluded - Central",
    "STOP-NORREPORT", "STOP-CENTRAL",
    "2026-10-02T06:00:00Z", "2026-10-02T07:00:00Z",
    []
);