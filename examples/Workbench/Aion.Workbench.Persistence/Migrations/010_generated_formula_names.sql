-- Both publication paths hold the workspace lock before allocating a name.
-- Archived and renamed series still own their original identifiers.
CREATE OR REPLACE FUNCTION next_formula_name(label text) RETURNS text LANGUAGE plpgsql AS $$
DECLARE
    base text := ltrim(regexp_replace(replace(lower(label COLLATE "C"), ' ', '_'),
                                     '[^a-z0-9_]', '', 'g'), '_');
    candidate text;
    suffix text;
    counter integer := 0;
    n integer;
BEGIN
    IF base = '' THEN base := 'series'; END IF;
    -- A leading digit would be parsed as a literal, so keep it after a prefix.
    IF base ~ '^[0-9]' THEN base := 'series_' || left(base, 193); END IF;
    candidate := base;
    WHILE EXISTS (SELECT FROM time_series WHERE formula_name = candidate) LOOP
        counter := counter + 1;
        n := counter;
        suffix := '';
        WHILE n > 0 LOOP
            n := n - 1;
            suffix := chr(97 + n % 26) || suffix;
            n := n / 26;
        END LOOP;
        candidate := left(base, 199 - length(suffix)) || '_' || suffix;
    END LOOP;
    RETURN candidate;
END $$;

-- Only replace machine-generated source names. Explicit formula names stay reserved.
ALTER TABLE time_series DISABLE TRIGGER immutable_series_names;
DO $$
DECLARE
    source record;
BEGIN
    FOR source IN SELECT id, display_name FROM time_series
                  WHERE kind = 'Source' AND formula_name = 's_' || replace(id::text, '-', '')
                  ORDER BY id
    LOOP
        UPDATE time_series SET formula_name = next_formula_name(source.display_name) WHERE id = source.id;
    END LOOP;
END $$;
ALTER TABLE time_series ENABLE TRIGGER immutable_series_names;

-- Render old expressions with their current input names without rewriting immutable
-- revisions, execution plans, dependency IDs or source offsets.
CREATE OR REPLACE FUNCTION readable_expression(revision uuid, expression_text text)
RETURNS text LANGUAGE plpgsql STABLE STRICT AS $$
DECLARE
    dependency record;
BEGIN
    IF expression_text ~ '\ms_[0-9a-f]{32}\M' THEN
        FOR dependency IN
            SELECT 's_' || replace(s.id::text, '-', '') AS old_name, s.formula_name
            FROM formula_dependency d JOIN time_series s ON s.id = d.input_series_id
            WHERE d.formula_revision_id = revision AND s.kind = 'Source'
        LOOP
            expression_text := regexp_replace(expression_text, '\m' || dependency.old_name || '\M',
                                              dependency.formula_name, 'g');
        END LOOP;
    END IF;
    RETURN expression_text;
END $$;
