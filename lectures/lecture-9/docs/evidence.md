# Lecture 9 – Transactions and Concurrency

## 1. Objective

The objective of this exercise is to implement a booking transaction that prevents double booking when multiple passengers attempt to reserve the last available seat on the same trip.

The implementation must protect the following invariants:

- The reserved-seat count must never exceed the trip capacity.
- The reserved-seat count must match the number of committed bookings for the trip.
- A failed or rolled-back booking must not leave a reservation behind.
- Repeated successful requests must not reserve additional seats.

## 2. Setup and reproduction

The exercise uses PostgreSQL 17 running in Docker.

From the `lectures/lecture-9` directory, start the database:

```powershell
docker compose up -d --wait postgres
```

Reset the database and load the booking function:

```powershell
docker compose exec -T postgres bash /lab/run.sh reset
```

Inspect the database:

```powershell
docker compose exec -T postgres bash /lab/run.sh inspect
```

Open two separate database sessions, A and B:

```powershell
docker compose exec postgres psql -X -U mobility -d mobility_l09 -v ON_ERROR_STOP=1 -v VERBOSITY=verbose
```

The database fixture contains four trips:

| Trip | Status | Capacity |
|---|---|---:|
| T-LAST | Scheduled | 1 |
| T-TWO | Scheduled | 2 |
| T-OTHER | Scheduled | 2 |
| T-CANCELLED | Cancelled | 1 |

All experiments were performed at the `READ COMMITTED` isolation level. The database was reset between experiments.

## 3. Unsafe booking implementation

The supplied unsafe implementation separates reading availability from updating the reserved-seat counter.

Relevant files:

- [Unsafe read](../sql/unsafe-read.sql)
- [Unsafe write](../sql/unsafe-write.sql)
- [Database schema](../database/setup.sql)

### Experiment 1 – Double booking

Both sessions started a transaction and read the availability of `T-LAST` before either session performed a write.

1. A read `reserved_seats = 0`.
2. B read `reserved_seats = 0`.
3. A updated the counter to 1, inserted a booking and committed.
4. B updated the counter to 1 using its previously observed value, inserted a booking and committed.

Both transactions succeeded without errors.

Actual database output:

```text
id     | status    | capacity | reserved_seats | booking_count | counts_agree
T-LAST | Scheduled | 1        | 1              | 2             | f
```

```text
id | request_id | passenger_id | trip_id
1  | unsafe-A   | passenger-A  | T-LAST
2  | unsafe-B   | passenger-B  | T-LAST
```

The result demonstrates a lost update. Session B overwrites the counter using stale information.

Using `BEGIN` and `COMMIT` ensures that the operations within each transaction are atomic, but does not prevent decisions based on previously read values at `READ COMMITTED`.

The capacity constraint accepts the counter because its value is within the allowed range. However, the constraint does not compare the counter with the actual number of booking rows.

The booking invariant is therefore violated.

## 4. Conditional update

Implementation: [02-conditional.sql](../sql/variants/02-conditional.sql)

The conditional-update implementation combines the capacity check and counter increment into a single statement:

```sql
UPDATE lab09.trips
SET reserved_seats = reserved_seats + 1
WHERE id = p_trip_id
  AND status = 'Scheduled'
  AND reserved_seats < capacity
RETURNING id INTO v_trip_id;
```

If the update affects no rows, the function raises an exception before inserting a booking.

The booking insert and counter increment are performed within the same transaction.

To reproduce the experiments using this variant:

```powershell
Copy-Item sql/variants/02-conditional.sql sql/book.sql
docker compose exec -T postgres bash /lab/run.sh reset
```

### Experiment 2 – Competing bookings with commit

Session A:

```sql
BEGIN ISOLATION LEVEL READ COMMITTED;
SELECT lab09.book('request-A', 'passenger-A', 'T-LAST');
```

Session B:

```sql
BEGIN ISOLATION LEVEL READ COMMITTED;
SELECT lab09.book('request-B', 'passenger-B', 'T-LAST');
```

Session B waited while A held the row lock.

Session A committed:

```sql
COMMIT;
```

Session B was rejected:

```text
ERROR: P0001: Trip unavailable: T-LAST
```

Session B rolled back.

Actual final result:

```text
id     | capacity | reserved_seats | booking_count | counts_agree
T-LAST | 1        | 1              | 1             | t
```

```text
id | request_id | passenger_id | trip_id
1  | request-A  | passenger-A  | T-LAST
```

Only one booking was committed, preserving the invariant.

At `READ COMMITTED`, PostgreSQL waits for the competing transaction to finish and re-evaluates the update condition against the updated row. After A commits, the capacity condition is no longer satisfied.

### Experiment 3 – Competing bookings with rollback

The previous experiment was repeated, but session A executed:

```sql
ROLLBACK;
```

Session B successfully returned booking ID 2 and committed.

Actual final result:

```text
id     | capacity | reserved_seats | booking_count | counts_agree
T-LAST | 1        | 1              | 1             | t
```

```text
id | request_id | passenger_id | trip_id
2  | request-B  | passenger-B  | T-LAST
```

Both the booking and counter increment belonging to A were rolled back.

Session B was therefore able to reserve the available seat.

The gap in booking IDs is expected because PostgreSQL sequence increments are not rolled back.

## 5. Explicit row locking

Implementation: [03-row-lock.sql](../sql/variants/03-row-lock.sql)

The alternative implementation explicitly locks the trip before checking availability:

```sql
SELECT *
INTO v_trip
FROM lab09.trips
WHERE id = p_trip_id
FOR UPDATE;
```

After acquiring the lock, the function checks the trip status and capacity before updating the counter and inserting the booking.

To reproduce the experiments:

```powershell
Copy-Item sql/variants/03-row-lock.sql sql/book.sql
docker compose exec -T postgres bash /lab/run.sh reset
```

### Experiment 4 – Competing bookings with commit

The same competing-booking sequence as Experiment 2 was performed using the row-locking implementation.

Session B waited for A to commit and was subsequently rejected because the trip was full.

The final result contained one booking and one reserved seat.

### Experiment 5 – Competing bookings with rollback

The experiment was repeated with A rolling back instead of committing.

Session B successfully reserved the seat after A released its lock.

The final result contained one booking belonging to B and one reserved seat.

### Experiment 6 – Concurrent bookings on different trips

Session A booked `T-LAST` and left its transaction open.

Session B booked `T-OTHER` while A still held its lock.

Session B completed without waiting for A.

Both sessions committed successfully.

The result demonstrates that row-level locking allows passengers to book different trips concurrently, rather than unnecessarily serializing all bookings.

## 6. Comparison of approaches

| Property | Unsafe read and write | Conditional update | Explicit row locking |
|---|---|---|---|
| Prevents double booking | No | Yes | Yes |
| Preserves counter consistency | No | Yes | Yes |
| Competing writers may wait | Yes | Yes | Yes |
| Capacity decision | Previously read value | Atomic update condition | After acquiring row lock |
| Supports transaction rollback | Yes | Yes | Yes |
| Implementation complexity | Low | Low | Moderate |

Both safe approaches preserve the booking invariant.

The conditional update is preferred because the capacity requirement can be expressed directly in the update statement without a separate locking read.

Explicit row locking remains a useful alternative when more complex business rules must be evaluated before updating the trip.

## 7. Final implementation and idempotency

Final implementation:

- [book.sql](../sql/book.sql)
- [Saved final variant](../sql/variants/06-final.sql)

The final implementation combines three mechanisms:

1. A transaction-level advisory lock based on the request ID.
2. A conditional update protecting trip capacity.
3. The existing unique constraint on `request_id`.

The advisory lock is acquired using:

```sql
PERFORM pg_advisory_xact_lock(
    9010, hashtext(p_request_id)
);
```

This serializes concurrent requests sharing the same request ID.

After acquiring the lock, the function checks whether the request already exists.

- If the request ID, passenger and trip match, the original booking ID is returned.
- If the request ID exists with different details, the request is rejected.
- If the request does not exist, the function attempts to reserve a seat using the conditional update.

Checking for an existing booking before checking capacity allows a successful request to be repeated even when the trip has subsequently become full or cancelled.

The unique constraint provides an additional database-level guarantee that duplicate request IDs cannot be stored.

However, a unique request ID alone does not prevent two different requests from booking the same last seat. Capacity protection is still required.

### Transaction boundary

The function does not commit internally.

The counter increment and booking insert belong to the caller's transaction. A returned booking ID is only confirmed after the transaction commits.

If the transaction rolls back, neither change remains.

## 8. Concurrent repeated-request experiments

### Experiment 7 – Identical requests with commit

Both sessions executed:

```sql
BEGIN ISOLATION LEVEL READ COMMITTED;
SELECT lab09.book('repeat-A', 'passenger-A', 'T-TWO');
```

Session A remained open while B attempted the same request.

Session B waited for A to release the request-ID advisory lock.

After A committed, B returned the original booking ID and committed.

The final result contained one booking and one reserved seat, despite both calls succeeding.

### Experiment 8 – Identical requests with rollback

The previous experiment was repeated, but session A rolled back.

After A released the advisory lock, B found no existing committed booking and successfully created its own booking.

The final result contained one booking and one reserved seat.

This demonstrates that an unsuccessful transaction does not permanently reserve a request ID or a seat.

## 9. Concurrency experiment summary

All experiments used `READ COMMITTED`.

| Experiment | A action | B outcome | B waits | Bookings | Reserved seats | Counts agree |
|---|---|---|---|---:|---:|---|
| Unsafe booking | Commit | Commit | No | 2 | 1 | No |
| Conditional update | Commit | Rejected, P0001 | Yes | 1 | 1 | Yes |
| Conditional update | Rollback | Commit | Yes | 1 | 1 | Yes |
| Row lock | Commit | Rejected | Yes | 1 | 1 | Yes |
| Row lock | Rollback | Commit | Yes | 1 | 1 | Yes |
| Row lock, different trips | Commit | Commit | No | 2 | 2 | Yes |
| Repeated request | Commit | Original ID returned | Yes | 1 | 1 | Yes |
| Repeated request | Rollback | New booking created | Yes | 1 | 1 | Yes |

For the different-trip experiment, the booking and reservation counts are combined across both trips.

The unsafe and conditional-update experiments were recorded with database output. The remaining experiments were verified manually against the expected outcomes.

## 10. Automated correctness checks

The supplied checks are available in [check.sql](../sql/check.sql).

Restore the final implementation before running the checks:

```powershell
Copy-Item sql/variants/06-final.sql sql/book.sql
docker compose exec -T postgres bash /lab/run.sh reset
docker compose exec -T postgres bash /lab/run.sh check
```

The checks verify:

- Successful booking and returned booking ID.
- Repeated requests when a trip is full.
- Repeated requests after trip cancellation.
- Conflicting passenger and trip details for an existing request ID.
- Rejection of full, cancelled and missing trips.
- Multiple successful bookings on a trip with sufficient capacity.
- Rollback after a successful function call.
- Agreement between booking counts and reserved-seat counters.

Actual test output:

```text
Checking the booking function in one session. Concurrent cases are in README.md.
BEGIN
SET
TRUNCATE TABLE
UPDATE 4
CREATE FUNCTION
DO
ROLLBACK
Single-session checks passed. Existing experiment data was restored.
```

All supplied single-session checks passed.

These checks complement the two-session experiments rather than replacing them.

## 11. Design decisions

### Decision 1 – Conditional update instead of explicit row locking

**Choice:** Use a conditional update to protect trip capacity.

**Alternative:** Acquire an explicit row lock using `SELECT ... FOR UPDATE` before checking availability.

**Reason:** The capacity requirement is simple enough to be expressed directly in the update condition. This avoids a separate locking read and keeps the implementation concise.

**Evidence:** Experiments 2–5 demonstrate that both approaches preserve the invariant when competing transactions commit or roll back.

### Decision 2 – Request-ID advisory locking

**Choice:** Acquire a transaction-level advisory lock based on the request ID before checking for an existing booking.

**Alternative:** Rely on the unique constraint and implement explicit conflict handling when concurrent inserts attempt to use the same request ID.

**Reason:** Advisory locking simplifies repeated-request handling by ensuring that cooperating requests with the same ID are processed sequentially.

**Evidence:** Experiments 7 and 8 demonstrate correct behaviour when the original request commits or rolls back. The supplied checks also verify repeated requests and conflicting request details.

The unique constraint is retained as a database-level safeguard.

## 12. Limitations and future improvements

The experiments were conducted using a small fixture, two concurrent database sessions and the `READ COMMITTED` isolation level.

The following limitations remain:

- Performance under high concurrency has not been measured.
- Advisory lock hash collisions may cause unrelated requests to wait unnecessarily.
- Advisory locks require cooperating booking paths to follow the same locking convention.
- Deadlock handling and application-level retry policies have not been tested.
- Optimistic concurrency and higher isolation levels have not been evaluated.
- Table locking and trip-level advisory locking were not included in the comparison.

The scope was focused on the compulsory assignment's last-seat transaction and concurrency requirements rather than completing every supplementary weekly experiment.

A useful next experiment would be to execute many concurrent booking requests against the same trip and measure waiting times, successful bookings, rejected requests and final counter consistency.

## 13. Conclusion

The unsafe implementation demonstrated that transaction boundaries alone do not prevent double booking when availability decisions are based on stale values.

Both conditional updates and explicit row locking successfully protected the booking invariant.

The final implementation uses conditional updates for capacity protection and transaction-level advisory locks for concurrent repeated-request handling.

The concurrency experiments and supplied correctness checks demonstrate that the tested implementation preserves capacity, counter consistency, rollback behaviour and idempotency at `READ COMMITTED`.