const m = db.getSiblingDB("mobility");

const journeys = m.journey_search.find({
    _id: /^LAB05:/
}).toArray();

m.journey_search_by_trip.deleteMany({});

for (const journey of journeys) {
    for (const departure of journey.departures) {
        const document = {
            _id: [
                journey.cityId,
                journey.routeId,
                journey.fromStopId,
                journey.toStopId,
                journey.serviceDate,
                departure.tripId
            ].join(":"),

            cityId: journey.cityId,
            routeId: journey.routeId,
            fromStopId: journey.fromStopId,
            toStopId: journey.toStopId,
            tripId: departure.tripId,
            departureUtc: departure.departureUtc,
            arrivalUtc: departure.arrivalUtc,
            status: departure.status,
            availableSeats: departure.availableSeats,
            price: journey.price,
            currency: journey.currency,
            schemaVersion: 1
        };

        m.journey_search_by_trip.insertOne(document);
    }
}

print("Alternative document count:");
print(m.journey_search_by_trip.countDocuments({}));

print("Copies of LAB05-T-OK:");
printjson(
    m.journey_search_by_trip.find({
        tripId: "LAB05-T-OK"
    }).toArray()
);