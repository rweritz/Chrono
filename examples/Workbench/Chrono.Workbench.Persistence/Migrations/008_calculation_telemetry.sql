-- Carry only W3C IDs and flags through the two asynchronous handoffs.
-- A series coalesces changes, so keep just its latest trigger. Scheduling
-- and publication must continue to work even if no trace was sampled.
ALTER TABLE source_import ADD trace_parent varchar(55);
CREATE TABLE calculation_signal (
    series_id uuid PRIMARY KEY REFERENCES time_series,
    trace_parent varchar(55),
    changed_at timestamptz NOT NULL DEFAULT clock_timestamp()
);
INSERT INTO calculation_signal (series_id)
SELECT id FROM time_series WHERE desired_formula_revision_id IS NOT NULL;
