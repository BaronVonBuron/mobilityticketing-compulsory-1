const m = db.getSiblingDB("mobility");

function inspectPrices() {
    printjson(
        m.journey_search.find(
            { _id: /^LAB05:/ },
            {
                _id: 1,
                cityId: 1,
                routeId: 1,
                price: 1,
                currency: 1
            }
        ).sort({ _id: 1 }).toArray()
    );
}

print("Prices before update:");
inspectPrices();

print("Updating prices:");

printjson(
    m.journey_search.updateMany(
        {
            cityId: "CPH",
            routeId: "LINE-M2"
        },
        {
            $set: {
                price: NumberDecimal("40.00")
            }
        }
    )
);

print("Prices after update:");
inspectPrices();