CREATE OR REPLACE FUNCTION lab09.book(
    p_request_id text,
    p_passenger_id text,
    p_trip_id text
)
RETURNS bigint
LANGUAGE plpgsql
AS $$
DECLARE
    v_existing lab09.bookings%ROWTYPE;
    v_booking_id bigint;
    v_trip_id text;
BEGIN
    -- Serialize requests sharing the same request ID.
    PERFORM pg_advisory_xact_lock(
        9010, hashtext(p_request_id)
    );

    -- Check whether the request has already succeeded.
    SELECT *
    INTO v_existing
    FROM lab09.bookings
    WHERE request_id = p_request_id;

    IF FOUND THEN
        IF v_existing.passenger_id IS DISTINCT FROM p_passenger_id
           OR v_existing.trip_id IS DISTINCT FROM p_trip_id THEN
            RAISE EXCEPTION 'Request ID conflict: %', p_request_id;
        END IF;

        RETURN v_existing.id;
    END IF;

    -- Atomically reserve a seat if available.
    UPDATE lab09.trips
    SET reserved_seats = reserved_seats + 1
    WHERE id = p_trip_id
      AND status = 'Scheduled'
      AND reserved_seats < capacity
    RETURNING id INTO v_trip_id;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Trip unavailable: %', p_trip_id;
    END IF;

    -- Store the successful booking.
    INSERT INTO lab09.bookings (
        request_id,
        passenger_id,
        trip_id
    )
    VALUES (
        p_request_id,
        p_passenger_id,
        p_trip_id
    )
    RETURNING id INTO v_booking_id;

    RETURN v_booking_id;
END;
$$;