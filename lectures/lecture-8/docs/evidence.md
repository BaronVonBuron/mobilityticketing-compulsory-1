# Lecture 8 – Query Optimization

## 1. Objective

The objective is to optimize the departure-search query in MobilityTicketing while preserving its correctness.

The query retrieves the first 20 scheduled departures for a specified route and UTC calendar day, ordered by departure timestamp and ID.

The database contains 120,008 trips. Two routes were selected to compare different data distributions:

- R-7: 38 matching departures.
- R-0: 991 matching departures.

Both routes were tested for October 23, 2026.

## 2. Setup and reproduction

Run the following commands from the `lectures/lecture-8` directory:

```powershell
docker compose up -d --wait postgres
docker compose exec -T postgres bash /lab/run.sh reset
```

Run the baseline measurements before applying any additional indexes:

```powershell
docker compose exec -T postgres bash /lab/run.sh measure baseline R-7
docker compose exec -T postgres bash /lab/run.sh measure baseline R-0
```

Run the rewritten query:

```powershell
docker compose exec -T postgres bash /lab/run.sh measure candidate R-7
docker compose exec -T postgres bash /lab/run.sh measure candidate R-0
```

Apply the final index:

```powershell
docker compose exec -T postgres bash /lab/run.sh indexes
```

Verify correctness:

```powershell
docker compose exec -T postgres bash /lab/run.sh check
```

Repeat the candidate measurements to reproduce the optimized results.

Each measurement consists of one unrecorded warm-up run followed by five measured runs using execution plans with buffer statistics.

## 3. Baseline query

Source: [baseline.sql](../queries/baseline.sql)

The original query converts the departure timestamp into a UTC calendar date:

```sql
and (scheduled_departure_utc at time zone 'UTC')::date = :'query_day'::date
```

The execution plans showed sequential scans followed by explicit sorting for both routes.

| Metric | R-7 | R-0 |
|---|---:|---:|
| Median execution time | 7.503 ms | 15.091 ms |
| Execution time range | 7.021–8.120 ms | 14.619–15.650 ms |
| Matching rows | 38 | 991 |
| Rows removed by filter | 119970 | 119017 |
| Shared buffer hits | 1007 | 1007 |
| Sort method | Quicksort | Top-N heapsort |

The baseline examines the entire trips table, even though only 20 departures are returned.

Evidence:

- [Baseline R-7](baseline-r7.txt)
- [Baseline R-0](baseline-r0.txt)

## 4. Query rewrite

Source: [candidate.sql](../queries/candidate.sql)

The date conversion was replaced with a half-open UTC timestamp range:

```sql
select id, route_id, scheduled_departure_utc, status
from lab08.trips
where route_id = :'route_id'
  and status = 'Scheduled'
  and scheduled_departure_utc >=
      (:'query_day'::date::timestamp at time zone 'UTC')
  and scheduled_departure_utc <
      ((:'query_day'::date + 1)::timestamp at time zone 'UTC')
order by scheduled_departure_utc, id
limit :result_limit;
```

This avoids applying a date conversion to the indexed column and allows PostgreSQL to use timestamp range conditions in an index scan.

The exclusive upper boundary prevents departures at midnight on the following day from being included.

### Results without additional indexes

| Metric | R-7 | R-0 |
|---|---:|---:|
