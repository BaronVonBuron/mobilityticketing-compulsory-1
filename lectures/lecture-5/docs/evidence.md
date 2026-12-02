# Evidence

## 1. Setup and schema validation

MongoDB 8.0 was started using Docker Compose, and the supplied fixture data was loaded into the `mobility.journey_search` collection.

PostgreSQL remains the source of truth, while MongoDB provides a separate read model optimized for journey search.

### Validation tests

The `validation.js` script tests two invalid documents:

| Test | Expected result | Actual result |
|---|---|---|
| String instead of BSON date for departureUtc | Error 121 | Passed |
| Negative availableSeats | Error 121 | Passed |

Both invalid documents were rejected by the MongoDB schema validator.

This demonstrates that MongoDB can enforce data types and constraints despite its flexible document model.

## 2. Journey search

The journey search is implemented in `database/mongodb/lecture05/search.js` using a MongoDB aggregation pipeline.

The pipeline uses `$match` to select the relevant journey documents, `$unwind` to separate individual departures, `$match` to filter by status and time, `$project` to shape the results, and `$sort` to order departures chronologically.

The start of the time interval is inclusive (`$gte`), while the end is exclusive (`$lt`).

### Test results

| Test | Expected result | Actual result |
|---|---|---|
| Normal search | LAB05-T-OK | Passed |
| Exclusive end | Empty array | Passed |
| Inclusive start | LAB05-T-OK | Passed |
| Reverse direction | LAB05-T-E | Passed |
| Different date | LAB05-T-F | Passed |
| Unknown destination | Empty array | Passed |
| Invalid time interval | Rejected | Passed |
| Empty stop ID | Rejected | Passed |

All eight tests passed.

The initial journey search also returned the expected departure at 06:20 UTC, arrival at 06:40 UTC, price of 36.00 DKK and 10 available seats.

## 3. Array query bug

The `search_bug.js` script demonstrates the problem of querying multiple conditions on an array without using `$elemMatch`.

### Broken query

The broken query returned two documents:

- LAB05:A – correct match.
- LAB05:B – incorrect match.

Document B contains the following departures:

| Trip ID | Departure UTC | Status | Matches time | Matches status |
|---|---|---|---|---|
| LAB05-T-B1 | 05:55 | Scheduled | No | Yes |
| LAB05-T-B2 | 06:15 | Cancelled | Yes | No |

The query incorrectly matched document B because different elements of the departures array satisfied different conditions. Neither departure satisfied both conditions simultaneously.

### Fixed query

The query was corrected using `$elemMatch`, which requires the status and time conditions to be satisfied by the same array element.

After applying the fix, only document LAB05:A was returned.

The original journey search avoids this problem by using `$unwind` before filtering individual departures.

## 4. Updating duplicated data

The embedded document model stores the same trip in multiple journey documents. This makes journey searches convenient but introduces additional complexity when updating data.

### 4.1 Trip cancellation and idempotency

Implemented in `updates.js`.

The trip LAB05-T-OK appears in documents LAB05:A and LAB05:C.

Using `updateMany()` and `arrayFilters`, all occurrences of the trip were updated to have the status `Cancelled`.

| Operation | Matched documents | Modified documents |
|---|---:|---:|
| First cancellation | 2 | 2 |
| Second cancellation | 2 | 0 |

Repeating the operation did not modify any additional documents because both copies were already cancelled. This demonstrates idempotency.

Running the journey search after cancellation confirmed that the trip was no longer returned.

### 4.2 Data inconsistency and repair

Implemented in `inconsistency.js`.

After resetting the fixture, the trip was cancelled only in document LAB05:A, deliberately introducing an inconsistency.

| State | Nørreport to Airport | Nørreport to Central |
|---|---|---|
| Initial state | Trip found | Trip found |
| Partial cancellation | Empty | Trip found |
| After repair | Empty | Empty |

The repair operation matched two documents and modified one.

This demonstrates that duplicated data can produce inconsistent search results when updates do not reach every copy.

### 4.3 Rescheduling a trip

Implemented in `reschedule.js`.

Both copies of LAB05-T-OK were updated with a new departure time of 07:05 UTC and arrival time of 07:25 UTC.

The operation matched and modified two documents.

| Search interval | Returned trips |
|---|---|
| 06:00–07:00 | Empty |
| 07:00–08:00 | LAB05-T-EDGE, LAB05-T-OK |

The search correctly reflected the updated departure time and returned results in chronological order.

### 4.4 Updating displayed prices

Implemented in `price_update.js`.

The displayed price was changed from 36.00 DKK to 40.00 DKK for documents matching both cityId CPH and routeId LINE-M2.

| Document | Original price | Updated price |
|---|---:|---:|
| LAB05:A | 36.00 | 40.00 |
| LAB05:B | 36.00 | 36.00 |
| LAB05:C | 36.00 | 40.00 |
| LAB05:D | 36.00 | 36.00 |
| LAB05:E | 36.00 | 40.00 |
| LAB05:F | 36.00 | 40.00 |

The operation matched and modified four documents.

Document B was excluded because it belongs to a different route. Document D was excluded because it belongs to a different city, despite having the same route ID.

The update only affects the MongoDB search model and does not modify existing tickets in PostgreSQL.

### 4.5 Trade-offs

Denormalization makes journey searches convenient by storing relevant information together. However, duplicated information increases the complexity of updates and introduces a risk of inconsistency.

Idempotent updates make retrying operations safer, but `updateMany()` does not guarantee atomicity across multiple documents.

In a production system, a reliable synchronization mechanism between PostgreSQL and MongoDB would be necessary to maintain the search model.

## 5. Document growth

Implemented in `growth.js`.

A copy of document LAB05:A was created with the ID LAB05:GROWTH. Its departures array was replaced with 100 and subsequently 1,000 departures.

The document size was measured using `$bsonSize`, and the number of departures was verified using `$size`.

### Results

| Number of departures | BSON size (bytes) |
|---:|---:|
| 100 | 12,307 |
| 1,000 | 123,007 |

Increasing the number of departures by a factor of ten increased the document size by approximately the same factor.

The measured growth corresponds to approximately 123 additional bytes per departure.

### Growth boundary

MongoDB has a maximum BSON document size of 16 MiB. Unbounded arrays could eventually exceed this limit and increase the cost of reading and updating documents.

The existing model uses serviceDate as a natural boundary, grouping departures by service date rather than accumulating departures indefinitely.

We would retain this boundary and consider splitting documents into smaller time intervals if the number of daily departures becomes too large.

The experiment measures storage growth only. It does not measure query performance or update latency.

## 6. Alternative document model

Implemented in `alternative.js` and `alternative_search.js`.

The alternative model stores one dated trip and stop pair per document in the `journey_search_by_trip` collection.

Each document has a deterministic ID based on city, route, origin, destination, service date and trip ID.

### 6.1 Document creation

| Measurement | Result |
|---|---:|
| Original journey documents | 6 |
| Alternative documents | 10 |
| Copies of LAB05-T-OK | 2 |

The same trip still appears in multiple documents because it can be searched using different stop pairs.

### 6.2 Journey search

The alternative search uses `find()` with filtering, field projection and sorting instead of an aggregation pipeline with `$unwind`.

The search returns the same fields as the original implementation.

| Test | Result |
|---|---|
| Normal search | PASS |
| Exclusive end | PASS |
| Inclusive start | PASS |
| Reverse direction | PASS |
| Different service date | PASS |
| Unknown destination | PASS |
| Invalid time interval | PASS |
| Empty origin | PASS |

The tests verify returned trip IDs and input validation rather than comparing every returned field.

### 6.3 Trip cancellation

LAB05-T-OK was cancelled using `updateMany()`.

| Measurement | Result |
|---|---:|
| Matched documents | 2 |
| Modified documents | 2 |
| Cancelled trip excluded - Airport | PASS |
| Cancelled trip excluded - Central | PASS |

Unlike the embedded model, the alternative model does not require array filters when updating a departure.

However, both copies of the trip still need to be updated to maintain consistency.

## 7. Model comparison and design decision

| Aspect | Embedded model | Alternative model |
|---|---|---|
| Search | Aggregation pipeline with unwind | Simple find query |
| Document structure | Multiple departures per document | One departure per document |
| Data duplication | Trip data across stop pairs | Trip data across stop pairs and repeated journey metadata |
| Trip updates | Requires array filters | Direct field updates |
| Consistency | Multiple copies must be updated | Multiple copies must be updated |
| Document growth | Departure arrays increase in size | Individual documents remain relatively small |
| Document count | Fewer documents | More documents |

### Selected model

We have chosen to continue with the alternative model, `journey_search_by_trip`.

The main reasons are simpler search queries, simpler updates and more predictable individual document sizes.

The alternative model is well suited to our journey search use case because searches operate on individual departures within a specified time interval.

The disadvantage is that it creates more documents and repeats journey metadata. It also does not eliminate the consistency challenges associated with duplicated trip information.

### Limitations and next steps

The experiments were performed using a small fixture dataset. We have verified search behaviour and update correctness, but have not benchmarked query performance or total storage consumption between the two models.

A useful next step would be to evaluate indexing and query performance using a larger, more realistic dataset.

PostgreSQL remains the source of truth, while MongoDB acts as a dedicated journey search read model.