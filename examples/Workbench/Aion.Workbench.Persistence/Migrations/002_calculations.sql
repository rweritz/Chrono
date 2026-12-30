ALTER TABLE workspace ADD evaluator_version integer NOT NULL DEFAULT 1;
ALTER TABLE time_series DROP CONSTRAINT time_series_kind_check,
    ADD CHECK (kind IN ('Source', 'Derived')),
    ADD desired_formula_revision_id uuid;

CREATE TABLE formula_revision (
    id uuid PRIMARY KEY,
    series_id uuid NOT NULL REFERENCES time_series,
    revision_number integer NOT NULL CHECK (revision_number > 0),
    expression text NOT NULL,
    canonical_json text NOT NULL,
    language_version integer NOT NULL DEFAULT 1,
    missing_value_policy text NOT NULL,
    canonical_hash bytea NOT NULL,
    creation_key uuid UNIQUE,
    UNIQUE (series_id, id),
    UNIQUE (series_id, revision_number)
);
ALTER TABLE time_series ADD FOREIGN KEY (id, desired_formula_revision_id)
    REFERENCES formula_revision (series_id, id);

CREATE TABLE formula_dependency (
    formula_revision_id uuid NOT NULL REFERENCES formula_revision,
    input_series_id uuid NOT NULL REFERENCES time_series,
    PRIMARY KEY (formula_revision_id, input_series_id)
);

ALTER TABLE publication_attempt ALTER COLUMN idempotency_key DROP NOT NULL,
    DROP CONSTRAINT publication_attempt_status_check,
    ADD CHECK (status IN ('Running', 'Failed', 'Succeeded', 'Superseded')),
    ADD formula_revision_id uuid,
    ADD evaluator_version integer,
    ADD target_hash text,
    ADD error_at timestamptz,
    ADD error_start integer,
    ADD error_length integer,
    ADD FOREIGN KEY (series_id, formula_revision_id) REFERENCES formula_revision (series_id, id);
CREATE UNIQUE INDEX one_active_calculation ON publication_attempt (series_id)
    WHERE status = 'Running' AND formula_revision_id IS NOT NULL;
CREATE INDEX calculation_attempt_history ON publication_attempt (series_id, target_hash, created_at DESC)
    WHERE formula_revision_id IS NOT NULL;

CREATE TABLE attempt_dependency (
    attempt_id uuid NOT NULL REFERENCES publication_attempt,
    input_series_id uuid NOT NULL,
    input_version_id uuid NOT NULL,
    PRIMARY KEY (attempt_id, input_series_id),
    FOREIGN KEY (input_series_id, input_version_id) REFERENCES time_series_version (series_id, id)
);

ALTER TABLE time_series_version DROP CONSTRAINT time_series_version_operation_check,
    ADD CHECK (operation IN ('Initial', 'Calculation')),
    ADD formula_revision_id uuid,
    ADD evaluator_version integer,
    ADD target_hash text,
    ADD FOREIGN KEY (series_id, formula_revision_id) REFERENCES formula_revision (series_id, id),
    ADD CHECK (operation <> 'Calculation' OR
        (formula_revision_id IS NOT NULL AND evaluator_version IS NOT NULL AND target_hash IS NOT NULL)),
    ADD UNIQUE (series_id, target_hash);
CREATE TABLE version_dependency (
    version_id uuid NOT NULL REFERENCES time_series_version,
    input_series_id uuid NOT NULL,
    input_version_id uuid NOT NULL,
    PRIMARY KEY (version_id, input_series_id),
    FOREIGN KEY (input_series_id, input_version_id) REFERENCES time_series_version (series_id, id)
);

CREATE TRIGGER immutable_formulas BEFORE UPDATE OR DELETE ON formula_revision
    FOR EACH STATEMENT EXECUTE FUNCTION reject_mutation();
CREATE TRIGGER immutable_formula_dependencies BEFORE UPDATE OR DELETE ON formula_dependency
    FOR EACH STATEMENT EXECUTE FUNCTION reject_mutation();
CREATE TRIGGER immutable_version_dependencies BEFORE UPDATE OR DELETE ON version_dependency
    FOR EACH STATEMENT EXECUTE FUNCTION reject_mutation();

-- The desired revision and exact direct input pointers are the durable queue.
-- jsonb orders the identity keys consistently, independent of join order.
CREATE VIEW calculation_target AS
WITH bindings AS (
    SELECT s.id AS series_id, s.desired_formula_revision_id AS formula_revision_id,
           w.evaluator_version, s.current_version_id,
           jsonb_object_agg(i.id, i.current_version_id) AS inputs,
           bool_and(i.current_version_id IS NOT NULL) AS complete
    FROM time_series s
    JOIN workspace w ON w.id = s.workspace_id
    JOIN formula_dependency d ON d.formula_revision_id = s.desired_formula_revision_id
    JOIN time_series i ON i.id = d.input_series_id
    GROUP BY s.id, w.evaluator_version
)
SELECT b.*, encode(sha256(convert_to(jsonb_build_array(
    b.formula_revision_id, b.evaluator_version, b.inputs)::text, 'UTF8')), 'hex') AS target_hash
FROM bindings b;

-- Never run against a published but outdated upstream. UNION visits each
-- ancestor once per dependent, including at a diamond's shared ancestor.
-- PostgreSQL greatly overestimates this recursive join on small workspaces.
-- Keep runtime compilation out of the hot polling path without changing
-- server settings for larger point scans.
CREATE FUNCTION calculation_states() RETURNS TABLE (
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
    SELECT a.series_id, bool_or(u.state = 'Failed') AS blocked
    FROM ancestors a JOIN local_state u ON u.series_id = a.input_series_id
    WHERE u.state <> 'Current' GROUP BY a.series_id
)
SELECT t.series_id, t.formula_revision_id, t.evaluator_version, t.inputs, t.target_hash,
       t.complete AND w.series_id IS NULL AS ready, t.attempt_id,
       CASE WHEN w.blocked THEN 'Stale'
            WHEN NOT t.complete OR w.series_id IS NOT NULL THEN 'Recalculating'
            ELSE t.state END AS freshness,
       CASE WHEN w.blocked THEN 'An input calculation failed.'
            WHEN w.series_id IS NULL THEN t.detail END AS detail
FROM local_state t LEFT JOIN waiting w ON w.series_id = t.series_id;
$$;
CREATE VIEW calculation_state AS SELECT * FROM calculation_states();
