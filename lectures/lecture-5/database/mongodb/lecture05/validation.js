const m = db.getSiblingDB("mobility");

function testInvalidDocument(id, modify) {
    const invalid = m.journey_search.findOne({
        _id: "LAB05:A"
    });

    invalid._id = id;
    modify(invalid);

    try {
        m.journey_search.insertOne(invalid);
        print("FAIL: Invalid document was accepted");
    } catch (error) {
        if (error.code === 121) {
            print(`PASS: ${id} rejected with error 121`);
        } else {
            throw error;
        }
    }
}

// Test 1: Invalid departureUtc type
testInvalidDocument("LAB05:INVALID-DATE", (doc) => {
    doc.departures[0].departureUtc = "2026-10-02T06:20:00Z";
});

// Test 2: Negative available seats
testInvalidDocument("LAB05:INVALID-SEATS", (doc) => {
    doc.departures[0].availableSeats = NumberInt(-1);
});
