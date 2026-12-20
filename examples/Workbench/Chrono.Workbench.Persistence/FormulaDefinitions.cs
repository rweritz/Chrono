using Chrono.TimeSeries.Named;
using Chrono.TimeSeries.Formulas;
using Chrono.TimeSeries;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record FormulaDraft(string Expression, string? Unit, string MissingValuePolicy,
    string? Period = null, string? Alignment = null);

public sealed record DerivedIdentity(string DisplayName, string FormulaName, Guid CreationKey);

public sealed record FormulaInputVersion(Guid SeriesId, Guid VersionId, string FormulaName);

// Preserve the HTTP field names and UTC timestamps used by the Angular client.
public readonly record struct FormulaPoint(DateTime At, double Value);

public sealed record FormulaPreview(FormulaDiagnostic[] Diagnostics, List<FormulaPoint> Points,
    FormulaInputVersion[] Inputs, string? Unit, string? Period, string? Alignment);

public enum FormulaSaveOutcome { Accepted, NoChange, Missing, Stale, NameConflict, KeyConflict }

public sealed record FormulaSave(FormulaSaveOutcome Outcome, Guid SeriesId = default,
    Guid DesiredFormulaRevisionId = default, Guid? CurrentVersionId = null, string? Freshness = null);

public sealed class FormulaDefinitions(NpgsqlDataSource database, ILogger<FormulaDefinitions>? logger = null)
{
    private const int MaxPreviewPoints = 500;
    private const int MaxPreviewInputPoints = 500_000;

    private sealed record Series(SeriesDescriptor Input, Guid? CurrentVersionId, Guid? DesiredRevisionId,
        int RevisionNumber, byte[]? Hash, Guid[] Dependencies, bool Archived);

    // One snapshot of the workspace's identity metadata, desired graph and current
    // pointers. The selected versions are immutable, so preview can release its
    // connection before reading any points, even across a concurrent publication.
    private static async Task<Dictionary<Guid, Series>> ReadCatalogAsync(
        NpgsqlConnection connection, CancellationToken token)
    {
        await using var query = new NpgsqlCommand("""
            SELECT s.id, s.formula_name, s.display_name, s.unit, s.period, s.current_version_id,
                   f.id, coalesce(f.revision_number, 0), f.canonical_hash,
                   ARRAY(SELECT input_series_id FROM formula_dependency WHERE formula_revision_id = f.id),
                   s.archived
            FROM time_series s
            LEFT JOIN formula_revision f ON f.id = s.desired_formula_revision_id
            """, connection);
        await using var reader = await query.ExecuteReaderAsync(token);
        var series = new Dictionary<Guid, Series>();
        while (await reader.ReadAsync(token))
        {
            var input = new SeriesDescriptor(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), Enum.Parse<Period>(reader.GetString(4)));
            series.Add(input.Id, new Series(input,
                reader.IsDBNull(5) ? null : reader.GetGuid(5), reader.IsDBNull(6) ? null : reader.GetGuid(6),
                reader.GetInt32(7), reader.IsDBNull(8) ? null : reader.GetFieldValue<byte[]>(8),
                reader.GetFieldValue<Guid[]>(9), reader.GetBoolean(10)));
        }
        return series;
    }

    private static CompiledFormula Bind(FormulaDraft draft, Dictionary<Guid, Series> catalog, Series? target)
    {
        SeriesDescriptor? identity = target?.Input;
        var active = new SeriesCatalog(catalog.Values.Where(s => !s.Archived).Select(s => s.Input));
        var options = new FormulaOptions(FormulaData.ParsePolicy(draft.MissingValuePolicy), draft.Unit ?? identity?.Unit);
        var bound = new FormulaEngine(active).Compile(draft.Expression, options);

        if ((draft.Period is not null && draft.Period != bound.OutputPeriod.ToString())
            || (draft.Alignment is not null && draft.Alignment != bound.Alignment)
            || (identity is not null && (identity.Unit != bound.OutputUnit || identity.Period != bound.OutputPeriod
                || identity.Alignment != bound.Alignment)))
            throw Invalid(draft, "The result must match the series unit, period and alignment.");

        // Only desired revisions constrain edits. Historical definitions have no graph edges here.
        if (identity is not null && CalculationGraph.WouldCreateCycle(
            identity.Id, bound.Dependencies, id => catalog[id].Dependencies))
            throw Invalid(draft, "This definition creates a dependency cycle.");
        return bound;
    }

    private static FormulaException Invalid(FormulaDraft draft, string message) =>
        new(new FormulaDiagnostic(message, 0, draft.Expression.Length));

    public async Task<FormulaPreview?> PreviewAsync(FormulaDraft draft, Guid? seriesId,
        DateTime? from, DateTime? to, CancellationToken token)
    {
        Dictionary<Guid, Series> catalog;
        await using (var connection = await database.OpenConnectionAsync(token))
            catalog = await ReadCatalogAsync(connection, token);
        Series? target = seriesId is Guid id ? catalog.GetValueOrDefault(id) : null;
        if (seriesId.HasValue && (target?.DesiredRevisionId is null || target.Archived))
            return null;

        FormulaInputVersion[] inputs = [];
        CompiledFormula? bound = null;
        try
        {
            bound = Bind(draft, catalog, target);
            if (from is null || to is null)
                return new FormulaPreview([], [], [], bound.OutputUnit, bound.OutputPeriod.ToString(), bound.Alignment);

            inputs = bound.Dependencies.Select(inputId =>
            {
                Series series = catalog[inputId];
                if (series.CurrentVersionId is not Guid versionId)
                    throw Invalid(draft, $"No published version is available for {series.Input.Name}.");
                return new FormulaInputVersion(inputId, versionId, series.Input.Name);
            }).ToArray();

            var points = new List<FormulaPoint>();
            var versions = inputs.ToDictionary(i => i.SeriesId, i => i.VersionId);
            var period = bound.OutputPeriod;
            if (FormulaRollups.Boundary(from, period) is { } start)
            {
                var stop = FormulaRollups.Boundary(to, period);
                await foreach (var point in FormulaEngine.EvaluateAsync(bound,
                    new FormulaData(database, versions, MaxPreviewInputPoints), start, stop, token))
                {
                    points.Add(new FormulaPoint(point.Timestamp.UtcDateTime, point.Value));
                    if (points.Count == MaxPreviewPoints)
                        break;
                }
            }
            return new FormulaPreview([], points, inputs, bound.OutputUnit, bound.OutputPeriod.ToString(), bound.Alignment);
        }
        catch (FormulaException error)
        {
            return new FormulaPreview([error.Diagnostic], [], inputs, bound?.OutputUnit, bound?.OutputPeriod.ToString(), bound?.Alignment);
        }
    }

    public Task<FormulaSave> CreateAsync(DerivedIdentity identity, FormulaDraft draft, CancellationToken token) =>
        SaveAsync(Guid.NewGuid(), identity, null, draft, token);

    public Task<FormulaSave> UpdateAsync(Guid seriesId, Guid expectedRevision, FormulaDraft draft, CancellationToken token) =>
        SaveAsync(seriesId, null, expectedRevision, draft, token);

    private async Task<FormulaSave> SaveAsync(Guid seriesId, DerivedIdentity? creation,
        Guid? expectedRevision, FormulaDraft draft, CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        using var trigger = CalculationTelemetry.Traces.StartActivity("calculation.definition");
        // Serialize graph changes before taking the snapshot. Otherwise two
        // independently valid edits could together introduce a cycle.
        await WorkbenchDatabase.LockWorkspaceAsync(connection, transaction, token);
        var catalog = await ReadCatalogAsync(connection, token);
        Series? target = catalog.GetValueOrDefault(seriesId);
        if (creation is null)
        {
            if (target?.DesiredRevisionId is null || target.Archived)
                return new FormulaSave(FormulaSaveOutcome.Missing);
            if (target.DesiredRevisionId != expectedRevision)
                return new FormulaSave(FormulaSaveOutcome.Stale);
        }

        CompiledFormula bound = Bind(draft, catalog, target);
        if (creation is not null)
        {
            var existing = await CreateIdentityAsync(connection, seriesId, creation, bound, token);
            if (existing is not null)
                return existing;
        }
        else if (bound.Hash.AsSpan().SequenceEqual(target!.Hash))
        {
            trigger?.SetTag("chrono.outcome", "NoChange").SetTag("chrono.series.id", seriesId.ToString());
            logger?.LogInformation("NoChange series {SeriesId} revision {RevisionId}", seriesId, expectedRevision);
            return await ResultAsync(connection, seriesId, FormulaSaveOutcome.NoChange, token);
        }

        // Advancing the desired pointer makes the new target discoverable by
        // the worker in the same commit as the immutable revision and edges.
        await using var save = new NpgsqlCommand("""
            INSERT INTO formula_revision (id, series_id, revision_number, expression, canonical_json,
                                          missing_value_policy, canonical_hash, creation_key)
            VALUES (@revision, @series, @number, @expression, @canonical, @policy, @hash, @key);
            INSERT INTO formula_dependency (formula_revision_id, input_series_id)
            SELECT @revision, unnest(@dependencies);
            UPDATE time_series SET desired_formula_revision_id = @revision WHERE id = @series
            """, connection);
        save.Parameters.AddWithValue("revision", Guid.NewGuid());
        save.Parameters.AddWithValue("series", seriesId);
        save.Parameters.AddWithValue("number", (target?.RevisionNumber ?? 0) + 1);
        save.Parameters.AddWithValue("expression", draft.Expression);
        save.Parameters.AddWithValue("canonical", bound.CanonicalJson);
        save.Parameters.AddWithValue("policy", draft.MissingValuePolicy);
        save.Parameters.AddWithValue("hash", bound.Hash);
        save.Parameters.AddWithValue("key", NpgsqlDbType.Uuid, (object?)creation?.CreationKey ?? DBNull.Value);
        save.Parameters.AddWithValue("dependencies", bound.Dependencies);
        await save.ExecuteNonQueryAsync(token);
        FormulaSave result = await ResultAsync(connection, seriesId, FormulaSaveOutcome.Accepted, token);
        trigger?.SetTag("chrono.series.id", seriesId.ToString())
            .SetTag("chrono.revision.id", result.DesiredFormulaRevisionId.ToString());
        await CalculationTelemetry.SignalAsync(connection, seriesId, true, token);
        await transaction.CommitAsync(token);
        logger?.LogInformation("Queued series {SeriesId} revision {RevisionId}", seriesId, result.DesiredFormulaRevisionId);
        return result;
    }

    // A replay returns the original identity, even after an edit or publication.
    // Only the request that inserted a new row may append the first revision.
    private static async Task<FormulaSave?> CreateIdentityAsync(NpgsqlConnection connection,
        Guid seriesId, DerivedIdentity creation, CompiledFormula bound, CancellationToken token)
    {
        await using var replay = new NpgsqlCommand("""
            SELECT f.series_id, s.creation_display_name = $2 AND s.formula_name = $3 AND f.canonical_hash = $4
            FROM formula_revision f JOIN time_series s ON s.id = f.series_id
            WHERE f.creation_key = $1
            """, connection);
        replay.Parameters.AddWithValue(creation.CreationKey);
        replay.Parameters.AddWithValue(creation.DisplayName);
        replay.Parameters.AddWithValue(creation.FormulaName);
        replay.Parameters.AddWithValue(bound.Hash);
        Guid? existing = null;
        await using (var reader = await replay.ExecuteReaderAsync(token))
        {
            if (await reader.ReadAsync(token))
            {
                if (!reader.GetBoolean(1))
                    return new FormulaSave(FormulaSaveOutcome.KeyConflict);
                existing = reader.GetGuid(0);
            }
        }
        if (existing is Guid original)
            return await ResultAsync(connection, original, FormulaSaveOutcome.Accepted, token);

        await using var create = new NpgsqlCommand("""
            INSERT INTO time_series (id, display_name, creation_display_name, formula_name, kind, unit, period, alignment)
            SELECT $1, $2, $2, $3, 'Derived', $4, $5, $6
            WHERE NOT EXISTS (SELECT FROM source_import WHERE display_name = $2)
            ON CONFLICT DO NOTHING
            """, connection);
        create.Parameters.AddWithValue(seriesId);
        create.Parameters.AddWithValue(creation.DisplayName);
        create.Parameters.AddWithValue(creation.FormulaName);
        create.Parameters.AddWithValue(bound.OutputUnit);
        create.Parameters.AddWithValue(bound.OutputPeriod.ToString());
        create.Parameters.AddWithValue(bound.Alignment);
        if (await create.ExecuteNonQueryAsync(token) == 0)
            return new FormulaSave(FormulaSaveOutcome.NameConflict);
        return null;
    }

    private static async Task<FormulaSave> ResultAsync(
        NpgsqlConnection connection, Guid seriesId, FormulaSaveOutcome outcome, CancellationToken token)
    {
        await using var query = new NpgsqlCommand("""
            SELECT s.desired_formula_revision_id, s.current_version_id, c.freshness
            FROM time_series s JOIN calculation_state c ON c.series_id = s.id
            WHERE s.id = $1
            """, connection);
        query.Parameters.AddWithValue(seriesId);
        await using var reader = await query.ExecuteReaderAsync(token);
        await reader.ReadAsync(token);
        return new FormulaSave(outcome, seriesId, reader.GetGuid(0),
            reader.IsDBNull(1) ? null : reader.GetGuid(1), reader.GetString(2));
    }
}
