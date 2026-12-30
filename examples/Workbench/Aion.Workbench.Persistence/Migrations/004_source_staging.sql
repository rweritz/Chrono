-- Only initial imports reserve a name and a new identity. Updates take their
-- immutable shape from the series bound to the attempt.
ALTER TABLE source_import ALTER COLUMN display_name DROP NOT NULL,
    ALTER COLUMN unit DROP NOT NULL, ALTER COLUMN period DROP NOT NULL,
    ALTER COLUMN alignment DROP NOT NULL,
    ADD CHECK (num_nonnulls(display_name, unit, period, alignment) IN (0, 4));

-- A blank correction is a deletion, never a nullable published measurement.
-- The primary key also catches duplicate edits across separate upload batches.
CREATE TABLE source_correction (
    point_payload_id uuid NOT NULL REFERENCES point_payload ON DELETE CASCADE,
    observed_at timestamptz NOT NULL CHECK (isfinite(observed_at)),
    value double precision CHECK (value > '-Infinity' AND value < 'Infinity'),
    PRIMARY KEY (point_payload_id, observed_at)
);
