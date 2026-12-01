const m = db.getSiblingDB("mobility");

const original = m.journey_search.findOne({
    _id: "LAB05:A"
});

function measureGrowth(count) {
    const growth = {
        ...original,
        _id: "LAB05:GROWTH"
    };

    growth.departures = Array.from(
        { length: count },
        (_, i) => ({
            ...original.departures[0],
            tripId: `LAB05-GROWTH-${i}`
        })
    );

    m.journey_search.replaceOne(
        { _id: "LAB05:GROWTH" },
        growth,
        { upsert: true }
    );

    print(`Document with ${count} departures:`);

    printjson(
        m.journey_search.aggregate([
            {
                $match: {
                    _id: "LAB05:GROWTH"
                }
            },
            {
                $project: {
                    _id: 0,
                    bytes: {
                        $bsonSize: "$$ROOT"
                    },
                    departures: {
                        $size: "$departures"
                    }
                }
            }
        ]).toArray()
    );
}

measureGrowth(100);
measureGrowth(1000);