ALTER TABLE publication_attempt DROP CONSTRAINT publication_attempt_status_check,
    ADD CHECK (status IN ('Running', 'Failed', 'Succeeded', 'Superseded', 'NoChange')),
    ADD operation text NOT NULL DEFAULT 'Initial'
        CHECK (operation IN ('Initial', 'Calculation', 'Append', 'Correction', 'Replacement', 'Restore')),
    ADD base_version_id uuid,
    ADD restored_from_version_id uuid,
    ADD FOREIGN KEY (series_id, base_version_id) REFERENCES time_series_version (series_id, id),
    ADD FOREIGN KEY (series_id, restored_from_version_id) REFERENCES time_series_version (series_id, id),
    ADD CHECK ((operation = 'Restore') = (restored_from_version_id IS NOT NULL)),
    ADD CHECK ((operation IN ('Append', 'Correction', 'Replacement', 'Restore')) = (base_version_id IS NOT NULL));
UPDATE publication_attempt SET operation = 'Calculation' WHERE formula_revision_id IS NOT NULL;

ALTER TABLE time_series_version DROP CONSTRAINT time_series_version_operation_check,
    ADD CHECK (operation IN ('Initial', 'Calculation', 'Append', 'Correction', 'Replacement', 'Restore')),
    ADD predecessor_id uuid,
    ADD restored_from_version_id uuid,
    ADD FOREIGN KEY (series_id, predecessor_id) REFERENCES time_series_version (series_id, id),
    ADD FOREIGN KEY (series_id, restored_from_version_id) REFERENCES time_series_version (series_id, id),
    ADD CHECK ((operation = 'Restore') = (restored_from_version_id IS NOT NULL)),
    ADD CHECK (operation IN ('Initial', 'Calculation') OR predecessor_id IS NOT NULL);

ALTER TABLE sheet_column DROP CONSTRAINT sheet_column_selection_check,
    ADD pinned_version_id uuid,
    ADD CHECK ((selection = 'FollowCurrent' AND pinned_version_id IS NULL)
            OR (selection = 'Pinned' AND pinned_version_id IS NOT NULL)),
    ADD FOREIGN KEY (series_id, pinned_version_id) REFERENCES time_series_version (series_id, id);

-- A failed target bound to a previous upstream result must stop blocking the
-- graph as soon as that upstream is recalculating. Only report failures whose
-- own ancestors are all Current, including on branches that meet at a fan-in.
CREATE OR REPLACE FUNCTION calculation_states() RETURNS TABLE (
    series_id uuid, formula_revision_id uuid, evaluator_version integer,
    inputs jsonb, target_hash text, ready boolean, attempt_id uuid,
    freshness text, detail text
) LANGUAGE sql STABLE SET jit = off AS $$
WITH RECURSIVE local_state AS (
    SELECT t.*, a.detail, a.id AS attempt_id,
           CASE WHEN v.target_hash = t.target_hash THEN 'Current'
                WHEN a.status = 'Failed' THEN 'Failed'
                ELSE 'Recalculating' END AS state
    FROM calculation_target t
    LEFT JOIN time_series_version v ON v.id = t.current_version_id
    LEFT JOIN LATERAL (
        SELECT id, status, detail FROM publication_attempt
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
    SELECT w.series_id, min(s.formula_name) FILTER (WHERE w.state = 'Failed'
        AND NOT EXISTS (SELECT FROM waiting older WHERE older.series_id = w.input_series_id)) AS failed_input
    FROM waiting w JOIN time_series s ON s.id = w.input_series_id
    GROUP BY w.series_id
)
SELECT t.series_id, t.formula_revision_id, t.evaluator_version, t.inputs, t.target_hash,
       t.complete AND b.series_id IS NULL AS ready, t.attempt_id,
       CASE WHEN b.failed_input IS NOT NULL THEN 'Stale'
            WHEN NOT t.complete OR b.series_id IS NOT NULL THEN 'Recalculating'
            ELSE t.state END AS freshness,
       CASE WHEN b.failed_input IS NOT NULL THEN 'Input calculation failed: ' || b.failed_input
            WHEN b.series_id IS NULL THEN t.detail END AS detail
FROM local_state t LEFT JOIN blockers b ON b.series_id = t.series_id;
$$;
