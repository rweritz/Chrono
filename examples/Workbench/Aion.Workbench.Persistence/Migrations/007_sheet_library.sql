-- Deleting a layout removes only the references owned by that layout.
ALTER TABLE sheet_column DROP CONSTRAINT sheet_column_sheet_id_fkey,
    ADD FOREIGN KEY (sheet_id) REFERENCES calculation_sheet ON DELETE CASCADE;

-- Older workspaces allowed duplicate and unbounded titles. Keep the first
-- layout under each original name, skipping any suffixes already in use.
DO $$
DECLARE
    item record;
    base_title text;
    candidate text;
    suffix text;
    ordinal integer;
BEGIN
    FOR item IN
        SELECT id, workspace_id, title FROM (
            SELECT *, row_number() OVER (PARTITION BY workspace_id, title ORDER BY id) AS occurrence
            FROM calculation_sheet
        ) sheets
        WHERE occurrence > 1 OR title <> trim(title) OR length(title) NOT BETWEEN 1 AND 200
        ORDER BY id
    LOOP
        base_title := coalesce(nullif(left(trim(item.title), 200), ''), 'Sheet');
        candidate := base_title;
        ordinal := 1;
        WHILE EXISTS (SELECT FROM calculation_sheet
                      WHERE workspace_id = item.workspace_id AND id <> item.id AND title = candidate) LOOP
            ordinal := ordinal + 1;
            suffix := ' (' || ordinal || ')';
            candidate := left(base_title, 200 - length(suffix)) || suffix;
        END LOOP;
        UPDATE calculation_sheet SET title = candidate, revision = revision + 1 WHERE id = item.id;
    END LOOP;
END;
$$;

ALTER TABLE calculation_sheet ADD CONSTRAINT unique_sheet_title UNIQUE (workspace_id, title);

-- A derived create replay must compare the original request, even after a rename.
ALTER TABLE time_series ADD COLUMN creation_display_name text;
UPDATE time_series SET creation_display_name = display_name WHERE kind = 'Derived';
CREATE TRIGGER immutable_series_names BEFORE UPDATE OF formula_name, creation_display_name ON time_series
    FOR EACH ROW WHEN (OLD.formula_name IS DISTINCT FROM NEW.formula_name
                     OR OLD.creation_display_name IS DISTINCT FROM NEW.creation_display_name)
    EXECUTE FUNCTION reject_mutation();
