ALTER TABLE publication_attempt
    ADD lease_owner uuid,
    ADD lease_expires_at timestamptz,
    ADD retry_count integer NOT NULL DEFAULT 0 CHECK (retry_count BETWEEN 0 AND 3),
    ADD next_retry_at timestamptz,
    ADD manual_retry_at timestamptz,
    ADD CHECK (next_retry_at IS NULL OR (status = 'Failed' AND retry_count < 3)),
    ADD CHECK (manual_retry_at IS NULL OR (status = 'Failed' AND next_retry_at IS NULL));

-- Keep the failed attempt and its diagnostics even after scheduling a retry.
-- A retry or interruption belongs only to its exact desired target. A changed
-- target starts at retry zero and never inherits an old failure or delay.
DROP VIEW calculation_state;
DROP FUNCTION calculation_states();
CREATE FUNCTION calculation_states() RETURNS TABLE (
    series_id uuid, formula_revision_id uuid, evaluator_version integer,
    inputs jsonb, target_hash text, ready boolean, attempt_id uuid,
    freshness text, detail text, blocking_series_ids uuid[],
    retry_count integer, next_retry_at timestamptz
) LANGUAGE sql STABLE SET jit = off AS $$
WITH RECURSIVE local_state AS (
    SELECT t.*, a.id AS attempt_id,
           CASE WHEN a.manual_retry_at IS NULL THEN a.detail END AS detail,
           CASE WHEN a.manual_retry_at IS NULL THEN coalesce(a.retry_count, 0) ELSE 0 END AS retry_count,
           a.next_retry_at,
           CASE WHEN v.target_hash = t.target_hash THEN 'Current'
                WHEN a.status = 'Failed' AND a.next_retry_at IS NULL AND a.manual_retry_at IS NULL THEN 'Failed'
                ELSE 'Recalculating' END AS state
    FROM calculation_target t
    LEFT JOIN time_series_version v ON v.id = t.current_version_id
    LEFT JOIN LATERAL (
        SELECT id, status, detail, retry_count, next_retry_at, manual_retry_at FROM publication_attempt
        WHERE series_id = t.series_id AND target_hash = t.target_hash AND formula_revision_id IS NOT NULL
        ORDER BY created_at DESC, id LIMIT 1
    ) a ON true
), ancestors AS (
    SELECT t.series_id, d.input_series_id
    FROM local_state t JOIN formula_dependency d ON d.formula_revision_id = t.formula_revision_id
    UNION
    SELECT a.series_id, d.input_series_id
    FROM ancestors a JOIN local_state t ON t.series_id = a.input_series_id
    JOIN formula_dependency d ON d.formula_revision_id = t.formula_revision_id
), waiting AS (
    SELECT a.series_id, a.input_series_id, u.state
    FROM ancestors a JOIN local_state u ON u.series_id = a.input_series_id
    WHERE u.state <> 'Current'
), blockers AS (
    -- A failure against an old upstream version stops blocking immediately
    -- when that upstream is recalculating. Include only the failed roots.
    SELECT w.series_id, array_agg(w.input_series_id ORDER BY w.input_series_id)
        FILTER (WHERE w.state = 'Failed' AND NOT EXISTS
            (SELECT FROM waiting older WHERE older.series_id = w.input_series_id)) AS failed
    FROM waiting w GROUP BY w.series_id
)
SELECT t.series_id, t.formula_revision_id, t.evaluator_version, t.inputs, t.target_hash,
       t.complete AND b.series_id IS NULL AS ready, t.attempt_id,
       CASE WHEN b.failed IS NOT NULL THEN 'Stale'
            WHEN NOT t.complete OR b.series_id IS NOT NULL THEN 'Recalculating'
            ELSE t.state END AS freshness,
       CASE WHEN b.failed IS NOT NULL THEN 'Input calculation failed: ' || s.formula_name
            WHEN b.series_id IS NULL THEN t.detail END AS detail,
       coalesce(b.failed, '{}'::uuid[]), t.retry_count,
       CASE WHEN b.series_id IS NULL THEN t.next_retry_at END
FROM local_state t LEFT JOIN blockers b ON b.series_id = t.series_id
LEFT JOIN time_series s ON s.id = b.failed[1];
$$;

CREATE VIEW calculation_state AS SELECT * FROM calculation_states();
CREATE VIEW eligible_calculation AS
SELECT c.* FROM calculation_state c
WHERE c.ready AND c.freshness = 'Recalculating'
  AND (c.next_retry_at IS NULL OR c.next_retry_at <= now())
  AND NOT EXISTS (SELECT FROM publication_attempt a
                  WHERE a.series_id = c.series_id AND a.status = 'Running');
