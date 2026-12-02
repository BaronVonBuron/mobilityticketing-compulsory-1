drop index if exists lab08.idx_trips_route;
drop index if exists lab08.idx_trips_scheduled_departure;

create index idx_trips_scheduled_departure
on lab08.trips (route_id, scheduled_departure_utc, id)
where status = 'Scheduled';