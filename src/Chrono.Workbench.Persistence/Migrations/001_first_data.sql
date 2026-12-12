CREATE TABLE workspace (
    id uuid PRIMARY KEY CHECK (id = '00000000-0000-0000-0000-000000000001')
);
INSERT INTO workspace VALUES ('00000000-0000-0000-0000-000000000001');

CREATE TABLE time_series (
    id uuid PRIMARY KEY,
    workspace_id uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000001' REFERENCES workspace,
    display_name text NOT NULL CHECK (length(trim(display_name)) BETWEEN 1 AND 200),
    formula_name text NOT NULL CHECK (formula_name ~ '^[a-z][a-z0-9_]*$'),
    kind text NOT NULL DEFAULT 'Source' CHECK (kind = 'Source'),
    unit text NOT NULL CHECK (length(trim(unit)) BETWEEN 1 AND 64),
    period text NOT NULL,
    alignment text NOT NULL CHECK (alignment = CASE WHEN period = 'NonStandard' THEN 'Unrestricted' ELSE 'UTC' END),
    archived boolean NOT NULL DEFAULT false,
    current_version_id uuid,
    UNIQUE (workspace_id, display_name),
    UNIQUE (workspace_id, formula_name)
);

CREATE TABLE publication_attempt (
    id uuid PRIMARY KEY,
    idempotency_key uuid NOT NULL UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now(),
    status text NOT NULL CHECK (status IN ('Running', 'Failed', 'Succeeded')),
    detail text,
    series_id uuid REFERENCES time_series,
    UNIQUE (id, series_id)
);

-- Only the intended identity and upload completion state survive staging.
-- No file, filename, column mapping or CSV digest is needed for recovery.
CREATE TABLE source_import (
    attempt_id uuid PRIMARY KEY REFERENCES publication_attempt,
    display_name text NOT NULL UNIQUE,
    unit text NOT NULL,
    period text NOT NULL,
    alignment text NOT NULL,
    point_count bigint CHECK (point_count > 0)
);

CREATE TABLE point_payload (
    id uuid PRIMARY KEY,
    attempt_id uuid NOT NULL UNIQUE REFERENCES publication_attempt,
    UNIQUE (id, attempt_id)
);
CREATE TABLE time_series_point (
    point_payload_id uuid NOT NULL REFERENCES point_payload ON DELETE CASCADE,
    observed_at timestamptz NOT NULL CHECK (isfinite(observed_at)),
    value double precision NOT NULL CHECK (value > '-Infinity' AND value < 'Infinity'),
    PRIMARY KEY (point_payload_id, observed_at)
);

CREATE TABLE time_series_version (
    id uuid PRIMARY KEY,
    series_id uuid NOT NULL REFERENCES time_series,
    revision_number integer NOT NULL DEFAULT 1 CHECK (revision_number > 0),
    operation text NOT NULL DEFAULT 'Initial' CHECK (operation = 'Initial'),
    attempt_id uuid NOT NULL UNIQUE,
    point_payload_id uuid NOT NULL UNIQUE,
    point_count bigint NOT NULL CHECK (point_count > 0),
    min_at timestamptz NOT NULL,
    max_at timestamptz NOT NULL CHECK (max_at >= min_at),
    payload_hash bytea NOT NULL,
    UNIQUE (series_id, revision_number),
    UNIQUE (series_id, id),
    FOREIGN KEY (point_payload_id, attempt_id) REFERENCES point_payload (id, attempt_id),
    FOREIGN KEY (attempt_id, series_id) REFERENCES publication_attempt (id, series_id) DEFERRABLE INITIALLY DEFERRED
);
ALTER TABLE time_series ADD FOREIGN KEY (id, current_version_id) REFERENCES time_series_version (series_id, id);

-- Check a COPY batch once, without a trigger lookup per point. A published
-- payload can never be extended, modified or removed by a cleanup operation.
CREATE FUNCTION protect_published_points() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF EXISTS (SELECT FROM affected a JOIN time_series_version v ON v.point_payload_id = a.point_payload_id) THEN
        RAISE EXCEPTION 'Published points are immutable';
    END IF;
    RETURN NULL;
END;
$$;
CREATE TRIGGER protect_insert AFTER INSERT ON time_series_point
    REFERENCING NEW TABLE AS affected FOR EACH STATEMENT EXECUTE FUNCTION protect_published_points();
CREATE TRIGGER protect_delete AFTER DELETE ON time_series_point
    REFERENCING OLD TABLE AS affected FOR EACH STATEMENT EXECUTE FUNCTION protect_published_points();

CREATE FUNCTION reject_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'Published versions and point values are immutable';
END;
$$;
CREATE TRIGGER immutable_points BEFORE UPDATE ON time_series_point
    FOR EACH STATEMENT EXECUTE FUNCTION reject_mutation();
CREATE TRIGGER immutable_versions BEFORE UPDATE OR DELETE ON time_series_version
    FOR EACH STATEMENT EXECUTE FUNCTION reject_mutation();

CREATE TABLE calculation_sheet (
    id uuid PRIMARY KEY,
    workspace_id uuid NOT NULL REFERENCES workspace,
    title text NOT NULL,
    revision bigint NOT NULL DEFAULT 1
);
INSERT INTO calculation_sheet (id, workspace_id, title) SELECT gen_random_uuid(), id, 'Sheet 1' FROM workspace;

CREATE TABLE sheet_column (
    id uuid PRIMARY KEY,
    sheet_id uuid NOT NULL REFERENCES calculation_sheet,
    position integer NOT NULL CHECK (position >= 0),
    series_id uuid NOT NULL REFERENCES time_series,
    selection text NOT NULL DEFAULT 'FollowCurrent' CHECK (selection = 'FollowCurrent'),
    UNIQUE (sheet_id, position)
);
