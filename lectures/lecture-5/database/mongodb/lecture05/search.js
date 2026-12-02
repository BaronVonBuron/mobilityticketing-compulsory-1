const m = db.getSiblingDB("mobility");

function search(cityId, fromStopId, toStopId, start, end) {
    if (
        typeof cityId !== "string" || cityId.trim() === "" ||
        typeof fromStopId !== "string" || fromStopId.trim() === "" ||
        typeof toStopId !== "string" || toStopId.trim() === ""
    ) {
        throw new Error("City and stop IDs must not be empty");
    }

    if (!(start instanceof Date) || !(end instanceof Date) ||
        !Number.isFinite(start.getTime()) ||
        !Number.isFinite(end.getTime()) ||
        end <= start) {
        throw new Error("Invalid time interval");
    }

    return m.journey_search.aggregate([
        {
            $match: { cityId, fromStopId, toStopId }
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
                cityId: 1,
                routeId: 1,
                fromStopId: 1,
                toStopId: 1,
                tripId: "$departures.tripId",
                departureUtc: "$departures.departureUtc",
                arrivalUtc: "$departures.arrivalUtc",
                availableSeats: "$departures.availableSeats",
                price: 1,
                currency: 1
            }
        },
        {
            $sort: { departureUtc: 1 }
        }
    ]).toArray();
}

const start = ISODate("2026-10-02T06:00:00Z");
const end = ISODate("2026-10-02T07:00:00Z");
const boundary = ISODate("2026-10-02T06:20:00Z");

function testSearch(name, from, to, start, end, expected) {
    const results = search("CPH", from, to, start, end);
    const actual = results.map(result => result.tripId);

    const passed =
        JSON.stringify(actual) === JSON.stringify(expected);

    print(`${passed ? "PASS" : "FAIL"}: ${name}`);
    printjson({ expected, actual });
}

// Test 1: Normal search
testSearch(
    "Normal search",
    "STOP-NORREPORT", "STOP-AIRPORT",
    start, end,
    ["LAB05-T-OK"]
);

// Test 2: Exclusive end
testSearch(
    "Exclusive end",
    "STOP-NORREPORT", "STOP-AIRPORT",
    start, boundary,
    []
);

// Test 3: Inclusive start
testSearch(
    "Inclusive start",
    "STOP-NORREPORT", "STOP-AIRPORT",
    boundary, end,
    ["LAB05-T-OK"]
);

// Test 4: Reverse direction
testSearch(
    "Reverse direction",
    "STOP-AIRPORT", "STOP-NORREPORT",
    start, end,
    ["LAB05-T-E"]
);

// Test 5: Different date
testSearch(
    "Different date",
    "STOP-NORREPORT", "STOP-AIRPORT",
    ISODate("2026-10-03T06:00:00Z"),
    ISODate("2026-10-03T07:00:00Z"),
    ["LAB05-T-F"]
);

// Test 6: Unknown destination
testSearch(
    "Unknown destination",
    "STOP-NORREPORT", "STOP-NO-MATCH",
    start, end,
    []
);

// Invalid input tests
function testInvalidInput(name, action) {
    try {
        action();
        print(`FAIL: ${name}`);
    } catch (error) {
        print(`PASS: ${name} - ${error.message}`);
    }
}

testInvalidInput("Invalid time interval", () => {
    search("CPH", "STOP-NORREPORT", "STOP-AIRPORT", end, start);
});

testInvalidInput("Empty stop ID", () => {
    search("CPH", "", "STOP-AIRPORT", start, end);
});