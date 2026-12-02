CREATE TABLE IF NOT EXISTS lab07.published_snapshots (
    id TEXT PRIMARY KEY,
    from_utc TIMESTAMPTZ NOT NULL,
    to_utc TIMESTAMPTZ NOT NULL,
    published_at_utc TIMESTAMPTZ NOT NULL,
    routes_json JSONB NOT NULL,

    CHECK (to_utc > from_utc),
    CHECK (to_utc - from_utc <= INTERVAL '24 hours')
);